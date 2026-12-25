namespace VacancyCollectorService.Application.Options;

public class CollectorOptions
{
    public const string SectionName = "Collector";

    public int IntervalDays { get; set; } = 5;
    public bool ScheduledCollection { get; set; } = true;
    public int RetryMinutes { get; set; } = 15;
    public int PollSeconds { get; set; } = 30;
    public int ProcessingTimeoutMinutes { get; set; } = 60;
    public int CollectionTimeoutMinutes { get; set; } = 60;

    public int PageSize { get; set; } = 100;

    public int MaxParallelKafkaMessages { get; set; } = 20;

    // ConfigurationBinder appends configured array entries to a non-empty initializer.
    // Defaults live in appsettings.json so each direction is collected exactly once.
    public string[] Professions { get; set; } = [];
}
