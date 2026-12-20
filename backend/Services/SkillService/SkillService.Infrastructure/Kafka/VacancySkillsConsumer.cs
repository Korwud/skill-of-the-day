using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SkillService.Application;

namespace SkillService.Infrastructure.Kafka;

public sealed class VacancySkillsConsumer(IConfiguration configuration, IServiceScopeFactory scopes,
    ILogger<VacancySkillsConsumer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = configuration["Kafka:BootstrapServers"],
            GroupId = configuration["Kafka:GroupId"] ?? "skill-vacancy-ingestion",
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
            EnableAutoOffsetStore = false
        }).Build();
        consumer.Subscribe(configuration["Kafka:ProcessedTopic"] ?? "vacancies.processed");
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var result = consumer.Consume(stoppingToken);
                try
                {
                    var message = result.Message?.Value is { } json
                        ? JsonSerializer.Deserialize<VacancySkillsMessage>(json, CatalogImport.Json) : null;
                    if (message is null) throw new ArgumentException("Пустое сообщение.");
                    if (message.Type != "snapshot-completed")
                    {
                        using var scope = scopes.CreateScope();
                        await scope.ServiceProvider.GetRequiredService<IVacancySkillsRepository>().IngestAsync(message, stoppingToken);
                    }
                    // Offset is acknowledged only after the database transaction committed.
                    consumer.Commit(result);
                }
                catch (Exception error) when (error is JsonException or ArgumentException)
                {
                    logger.LogWarning("Некорректный контракт навыков; Topic {Topic}, Partition {Partition}, Offset {Offset}",
                        result.Topic, result.Partition.Value, result.Offset.Value);
                    consumer.Commit(result);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception error)
        {
            logger.LogError(error, "Обработка навыков остановлена; неподтверждённое сообщение будет доставлено повторно.");
            throw;
        }
        finally { consumer.Close(); }
    }
}
