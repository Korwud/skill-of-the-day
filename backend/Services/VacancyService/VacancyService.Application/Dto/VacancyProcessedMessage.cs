using System.Text.Json.Serialization;

namespace VacancyService.Application.Dto;

public class VacancyProcessedMessage
{
    public string Type { get; set; } = "vacancy";
    public string Direction { get; set; } = string.Empty;
    public int? ExpectedVacancies { get; set; }
    public string? Region { get; set; }
    public string Level { get; set; } = "unspecified";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LevelClassifierVersion { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LevelClassificationIssue { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Levels { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LevelSource { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? DirectionRelevant { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DirectionClassifierVersion { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DirectionClassificationIssue { get; set; }
    public bool Remote { get; set; }
    public bool StructureRecognized { get; set; }
    public string[] Required { get; set; } = [];
    public string[] Desired { get; set; } = [];
    public string[] Mentioned { get; set; } = [];
    // Classification metadata stays in the internal payload; it is not employer text for the UI.
    public long? CatalogVersion { get; set; }
    public string? ClassifierVersion { get; set; }
    public string[] ClassificationIssues { get; set; } = [];
    public string[] UnrecognizedTerms { get; set; } = [];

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
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExperienceId { get; set; }

    public string? Employment { get; set; }

    public string? WorkFormat { get; set; }

    public List<string> KeySkills { get; set; } = [];

    public DateTimeOffset? PublishedAt { get; set; }

    public string Url { get; set; } = string.Empty;
}
