using System.Text.Json.Serialization;

namespace VacancyService.Application.Interfaces;

public sealed record VacancyReviewQuery(string Query = "", string Direction = "all", string Status = "all", int Page = 1, int PageSize = 25)
{
    public bool IsValid => Query.Length <= 120 && !Query.Any(char.IsControl) &&
        Direction is "all" or "analyst" or "csharp" or "qa" &&
        Status is "all" or "review" or "excluded" or "unrecognized" && Page is >= 1 and <= 100000 && PageSize is >= 1 and <= 100;
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveVacancyReviewRequest(bool? NeedsReview, bool? Excluded, long Revision)
{
    public bool IsValid => NeedsReview is not null && Excluded is not null && Revision is >= 0 and < long.MaxValue;
}

public sealed record VacancyReview(string Id, string Title, string? Url, string[] Directions,
    DateTimeOffset SnapshotDate, string[] Required, string[] Desired, string[] Mentioned,
    bool StructureRecognized, bool NeedsReview, bool Excluded, long Revision, DateTimeOffset? UpdatedAt);
public sealed record VacancyReviewPage(int Page, int PageSize, int Total, int Vacancies, int NeedsReview,
    int Excluded, int Unrecognized, int SnapshotCount, VacancyReview[] Items);
public sealed record VacancyReviewState(string Id, bool NeedsReview, bool Excluded, long Revision, DateTimeOffset? UpdatedAt);

public sealed class VacancyReviewNotFoundException() : Exception("Вакансия не найдена.");
public sealed class VacancyReviewConflictException() : Exception("Пометки изменены другим администратором. Загрузите актуальные данные и повторите изменение.");

public interface IVacancyReviewRepository
{
    Task<VacancyReviewPage> ListAsync(VacancyReviewQuery query, CancellationToken cancellation);
    Task<VacancyReviewState> SaveAsync(string id, SaveVacancyReviewRequest request, Guid actor, CancellationToken cancellation);
}
