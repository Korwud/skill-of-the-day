namespace VacancyCollectorService.Application.Options;

public class CollectorOptions
{
    public const string SectionName = "Collector";

    public int IntervalDays { get; set; } = 5;

    public int PageSize { get; set; } = 100;

    public int MaxParallelKafkaMessages { get; set; } = 20;

    public string[] Professions { get; set; } =
    [
        "C# разработчик",
        "Системный аналитик",
        "Тестировщик"
    ];
}