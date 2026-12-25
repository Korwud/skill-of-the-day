namespace VacancyService.Domain.Models;

// HTTP contract consumed by RecommendationService. No employer descriptions or quotes.
public sealed record SnapshotDocument(int SchemaVersion, string SnapshotId,
    DateTimeOffset CollectedAt, SnapshotVacancy[] Vacancies,
    string? ClassifierVersion = null, long? CatalogVersion = null, string? LevelClassifierVersion = null, string? DirectionClassifierVersion = null);

public sealed record SnapshotVacancy(string Id, string Direction, string Title, string Level,
    string Region, bool Remote, string[] Required, string[] Desired, string[] Mentioned,
    string? Url, bool StructureRecognized, bool Excluded = false, string? AreaId = null,
    string[]? Levels = null, string? LevelSource = null, bool DirectionRelevant = true);
