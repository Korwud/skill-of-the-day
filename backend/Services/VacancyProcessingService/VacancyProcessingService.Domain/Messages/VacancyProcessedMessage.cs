namespace VacancyProcessingService.Domain.Messages;

public class VacancyProcessedMessage
{
    public Guid Snapshot { get; set; }
    
    public string VacancyId { get; set; } = string.Empty;

    public IEnumerable<string> Directions { get; set; } = [];

    public DateTime CollectedAt { get; set; }

    public DateTime ProcessedAt { get; set; }

    public string Source { get; set; } = "hh.ru";

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string? Employer { get; set; }

    public string? Area { get; set; }

    public string? Experience { get; set; }

    public string? Employment { get; set; }

    public string? WorkFormat { get; set; }

    public decimal? SalaryFrom { get; set; }

    public decimal? SalaryTo { get; set; }

    public string? SalaryCurrency { get; set; }

    public bool? SalaryGross { get; set; }

    public List<string> KeySkills { get; set; } = [];

    public DateTimeOffset? PublishedAt { get; set; }

    public string? Url { get; set; }
}
