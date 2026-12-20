using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using VacancyService.Application.Dto;
using VacancyService.Application.Services;
using VacancyService.Application.Interfaces;

namespace VacancyService.Infrastructure.Kafka;

public class VacancyConsumer(
    IConfiguration configuration,
    IServiceScopeFactory scopeFactory,
    ILogger<VacancyConsumer> logger
) : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var consumerConfig = new ConsumerConfig
        {
            BootstrapServers = configuration["Kafka:BootstrapServers"],
            GroupId = configuration["Kafka:GroupId"],
            ClientId = configuration["Kafka:ClientId"],
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
            EnableAutoOffsetStore = false
        };

        using var consumer = new ConsumerBuilder<string, string>(consumerConfig).Build();

        var topic = configuration["Kafka:ProcessedTopic"];

        if (string.IsNullOrWhiteSpace(topic))
            throw new InvalidOperationException("Не задан Kafka:ProcessedTopic");

        consumer.Subscribe(topic);

        logger.LogInformation("Kafka Consumer запущен. Topic: {Topic}", topic);

        using var scope = scopeFactory.CreateScope();

        var vacancyManager = scope.ServiceProvider.GetRequiredService<VacancyManager>();

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                ConsumeResult<string, string>? result;

                try
                {
                    result = consumer.Consume(stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (result?.Message?.Value is null)
                {
                    logger.LogWarning(
                        "Получено пустое сообщение. Topic: {Topic}, Offset: {Offset}",
                        result?.Topic, result?.Offset);

                    consumer.Commit(result);
                    continue;
                }

                try
                {
                    var message = JsonSerializer.Deserialize<VacancyProcessedMessage>(result.Message.Value, JsonOptions);

                    if (message is null)
                    {
                        logger.LogWarning(
                            "Некорректное сообщение. Topic: {Topic}, Offset: {Offset}",
                            result.Topic, result.Offset);

                        consumer.Commit(result);
                        continue;
                    }

                    for (var attempt = 0; ; attempt++)
                    {
                        try
                        {
                            await vacancyManager.ProcessVacancy(message, stoppingToken);
                            break;
                        }
                        catch (SkillsNotReadyException) when (attempt < 10)
                        {
                            logger.LogInformation("Ожидание ID навыков. Snapshot {Snapshot}, Vacancy {VacancyId}, Attempt {Attempt}",
                                message.Snapshot, message.VacancyId, attempt + 1);
                            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                        }
                    }

                    consumer.Commit(result);

                    logger.LogInformation(
                        "Вакансия {VacancyId} сохранена. Snapshot: {Snapshot}",
                        message.VacancyId, message.Snapshot);
                }
                catch (JsonException exception)
                {
                    logger.LogError(
                        exception,
                        "Ошибка десериализации сообщения. Offset: {Offset}",
                        result.Offset);

                    consumer.Commit(result);
                }
                catch (ArgumentException exception)
                {
                    logger.LogWarning(exception, "Некорректный контракт сообщения. Offset: {Offset}", result.Offset);
                    consumer.Commit(result);
                }
                catch (OperationCanceledException)
                    when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    logger.LogError(
                        exception,
                        "Ошибка обработки вакансии. Offset: {Offset}. Сообщение не подтверждено.",
                        result.Offset);

                    throw;
                }
            }
        }
        finally
        {
            consumer.Close();
        }
    }
}
