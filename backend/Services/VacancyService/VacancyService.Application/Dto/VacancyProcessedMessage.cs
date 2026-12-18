namespace VacancyService.Application.Dto;

public class VacancyProcessedMessage
{
    public Guid Snapshot { get; set; }
    public string VacancyId { get; set; } = string.Empty;

    public List<string> Directions { get; set; } = [];

    public DateTimeOffset CollectedAt { get; set; }

    public DateTimeOffset ProcessedAt { get; set; }

    public string Source { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string? Employer { get; set; }

    public string? Area { get; set; }

    public string? Experience { get; set; }

    public string? Employment { get; set; }

    public string? WorkFormat { get; set; }

    public List<string> KeySkills { get; set; } = [];

    public DateTimeOffset? PublishedAt { get; set; }

    public string Url { get; set; } = string.Empty;
}
