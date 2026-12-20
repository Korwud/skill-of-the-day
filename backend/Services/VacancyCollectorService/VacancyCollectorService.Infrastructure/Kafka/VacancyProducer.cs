using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;
using VacancyCollectorService.Application.Interfaces;
using VacancyCollectorService.Domain.Messages;

namespace VacancyCollectorService.Infrastructure.Kafka;

public class VacancyProducer(IProducer<string, string> producer, string topic, ILogger<VacancyProducer> logger) : IVacancyProducer
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public async Task ProduceAsync(VacancyRawMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.Type == "vacancy" && string.IsNullOrWhiteSpace(message.VacancyId))
            throw new ArgumentException("VacancyId не может быть пустым.", nameof(message));
        
        if (message.Type == "vacancy" && string.IsNullOrWhiteSpace(message.VacancyJson))
            throw new ArgumentException("VacancyJson не может быть пустым.", nameof(message));

        if (message.Type == "vacancy" && string.IsNullOrWhiteSpace(message.DetailsJson))
            throw new ArgumentException("DetailsJson не может быть пустым.", nameof(message));

        var serializedMessage = JsonSerializer.Serialize(message, JsonOptions);

        var kafkaMessage = new Message<string, string>
        {
            Key = $"{message.Snapshot}:{message.Direction}:{message.VacancyId}",
            Value = serializedMessage,
            Timestamp = new Timestamp(DateTime.UtcNow, TimestampType.CreateTime),
            Headers = new Headers
            {
                { "content-type", Encoding.UTF8.GetBytes("application/json") },
                { "schema-version", Encoding.UTF8.GetBytes("1") }
            }
        };

        try
        {
            var deliveryResult = await producer.ProduceAsync(topic, kafkaMessage, cancellationToken);

            logger.LogInformation(
                "Вакансия {VacancyId} опубликована в Kafka. " +
                "Topic: {Topic}, Partition: {Partition}, Offset: {Offset}",
                message.VacancyId,
                deliveryResult.Topic,
                deliveryResult.Partition.Value,
                deliveryResult.Offset.Value);
        }
        catch (ProduceException<string, string> exception)
        {
            logger.LogError(
                exception,
                "Ошибка публикации вакансии {VacancyId} в Kafka.",
                message.VacancyId);

            throw;
        }
    }
}
