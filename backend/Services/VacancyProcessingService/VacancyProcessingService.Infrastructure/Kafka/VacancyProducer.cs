using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;
using VacancyProcessingService.Application.Interfaces;
using VacancyProcessingService.Domain.Messages;

namespace VacancyProcessingService.Infrastructure.Kafka;

public class VacancyProducer(
    IProducer<string, string> producer,
    string topic,
    ILogger<VacancyProducer> logger
) : IVacancyProducer
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    public async Task PublishAsync(VacancyProcessedMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var value = JsonSerializer.Serialize(message, JsonOptions);

        var kafkaMessage = new Message<string, string>
        {
            Key = $"{message.Snapshot}:{message.Direction}:{message.VacancyId}",
            Value = value,
            Timestamp = new Timestamp(DateTime.UtcNow),
            Headers = new Headers
            {
                { "content-type", System.Text.Encoding.UTF8.GetBytes("application/json") },
                { "schema-version", System.Text.Encoding.UTF8.GetBytes("1") }
            }
        };

        var result = await producer.ProduceAsync(topic, kafkaMessage, cancellationToken);

        logger.LogInformation(
            "Вакансия {VacancyId} опубликована в {Topic}, Partition: {Partition}, Offset: {Offset}",
            message.VacancyId,
            result.Topic,
            result.Partition.Value,
            result.Offset.Value);
    }
}
