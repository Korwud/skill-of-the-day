namespace VacancyCollectorService.Application.Models;

public sealed record CollectionRun(Guid Id, string Trigger, string Status, Guid? RequestedBy,
    DateTimeOffset CreatedAt, DateTimeOffset? StartedAt, DateTimeOffset UpdatedAt, DateTimeOffset? FinishedAt,
    int? Published, int? TotalFound, int? Skipped, int? Failed, string? Error);
public sealed record SnapshotProgress(Guid SnapshotId, string Direction, DateTimeOffset CollectedAt,
    int? Expected, int Received, bool Complete);
public sealed record CollectionStatus(bool Scheduled, int IntervalDays, int RetryMinutes,
    DateTimeOffset CheckedAt, DateTimeOffset? LastSuccessfulAt, DateTimeOffset? NextRunAt,
    CollectionRun? Active, CollectionRun[] History, SnapshotProgress[] Snapshots, bool SourceAvailable);
