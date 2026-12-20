using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;
using VacancyProcessingService.Application.Interfaces;
using VacancyProcessingService.Domain.Messages;

namespace VacancyProcessingService.Infrastructure.Kafka;

public class VacancyConsumer(
    IConsumer<string, string> consumer,
    ILogger<VacancyConsumer> logger
) : IVacancyConsumer, IDisposable
{
    private ConsumeResult<string, string>? _currentResult;
    
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    
    public VacancyRawMessage? Consume(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var result = consumer.Consume(cancellationToken);

            _currentResult = result;

            if (result.Message?.Value is null)
            {
                logger.LogWarning(
                    "Получено пустое Kafka-сообщение. Topic: {Topic}, Offset: {Offset}",
                    result.Topic,
                    result.Offset);

                Commit();
                continue;
            }

            try
            {
                var message = JsonSerializer.Deserialize<VacancyRawMessage>(result.Message.Value, JsonOptions);

                if (message is null || (message.Type == "vacancy" && string.IsNullOrWhiteSpace(message.VacancyId)))
                {
                    logger.LogWarning(
                        "Получено некорректное сообщение. Topic: {Topic}, Offset: {Offset}",
                        result.Topic,
                        result.Offset);

                    Commit();
                    continue;
                }

                return message;
            }
            catch (JsonException exception)
            {
                logger.LogError(
                    exception,
                    "Ошибка десериализации Kafka-сообщения. Topic: {Topic}, Offset: {Offset}",
                    result.Topic,
                    result.Offset);

                Commit();
            }
        }

        return null;
    }

    public void Commit()
    {
        if (_currentResult is null)
            return;

        consumer.Commit(_currentResult);
        _currentResult = null;
    }

    public void Dispose()
    {
        consumer.Close();
        consumer.Dispose();
    }
}
