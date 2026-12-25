using System.Text.Json.Serialization;
using SkillService.Domain;

namespace SkillService.Application;

public sealed record UnrecognizedQuery(string Query = "", string Status = "pending", string Direction = "all",
    int Page = 1, int PageSize = 25)
{
    public void Validate()
    {
        if (Query.Length > 120 || Query.Any(char.IsControl) ||
            !new[] { "pending", "all", "known", "linked", "created", "rejected" }.Contains(Status) ||
            (Direction != "all" && !CatalogImport.DirectionCodes.Contains(Direction)) ||
            Page is < 1 or > 100000 || PageSize is < 1 or > 100)
            throw new CatalogValidationException(new() { ["filters"] = ["Проверьте поиск, статус, направление и номер страницы."] });
    }
}

public sealed record UnrecognizedTerm(long Id, string Term, long Count, string[] Directions,
    string Status, long Revision, string? SkillCode, string? SkillName,
    DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt, DateTimeOffset? ReviewedAt, string? Reason);
public sealed record UnrecognizedPage(long CatalogVersion, int Page, int PageSize, int Total,
    int Pending, int Processed, int Known, long Occurrences, UnrecognizedTerm[] Items);
public sealed record TermReviewResult(long Id, string Status, long Revision, long CatalogVersion, string? SkillCode);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LinkTermRequest(long Revision, long CatalogVersion, string? SkillCode);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateTermRequest(long Revision, long CatalogVersion, SkillDefinition? Skill);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RejectTermRequest(long Revision, string? Reason);

public sealed class UnrecognizedTermNotFoundException() : Exception("Запись накопителя не найдена.");

public interface IUnrecognizedTermsRepository
{
    Task<UnrecognizedPage> ListAsync(UnrecognizedQuery query, CancellationToken cancellation);
    Task<TermReviewResult> LinkAsync(long id, LinkTermRequest request, Guid actor, CancellationToken cancellation);
    Task<TermReviewResult> CreateAsync(long id, CreateTermRequest request, Guid actor, CancellationToken cancellation);
    Task<TermReviewResult> RejectAsync(long id, RejectTermRequest request, Guid actor, CancellationToken cancellation);
}
