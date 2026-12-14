namespace VacancyCollectorService.Infrastructure.Configurations;

public class KafkaOptions
{
    public const string SectionName = "Kafka";

    public string BootstrapServers { get; set; } = string.Empty;

    public string RawTopic { get; set; } = "vacancies.raw";

    public string ClientId { get; set; } = "vacancy-collector";
}