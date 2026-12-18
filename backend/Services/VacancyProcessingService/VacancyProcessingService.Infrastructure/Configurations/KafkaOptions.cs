namespace VacancyProcessingService.Infrastructure.Configurations;

public class KafkaOptions
{
    public const string SectionName = "Kafka";

    public string BootstrapServers { get; set; } = "";

    public string GroupId { get; set; } = "vacancy-processing-service";

    public string RawTopic { get; set; } = "vacancies.raw";

    public string ProcessedTopic { get; set; } = "vacancies.processed";

    public string ClientId { get; set; } = "vacancy-processing-service";
}