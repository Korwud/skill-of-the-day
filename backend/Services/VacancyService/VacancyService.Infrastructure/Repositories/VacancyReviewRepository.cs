using System.Text.Json;
using Dapper;
using Npgsql;
using VacancyService.Application.Interfaces;

namespace VacancyService.Infrastructure.Repositories;

public sealed class VacancyReviewRepository(NpgsqlDataSource database) : IVacancyReviewRepository
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<VacancyReviewPage> ListAsync(VacancyReviewQuery query, CancellationToken cancellation)
    {
        if (!query.IsValid) throw new ArgumentException("Некорректные фильтры вакансий.");
        await using var connection = await database.OpenConnectionAsync(cancellation);
        // One MVCC statement keeps the counters, flags, selected snapshots and page consistent.
        // Deduplicate HH IDs across directions; keep all their current direction memberships.
        var json = await connection.QuerySingleAsync<string>(new("""
            WITH complete AS (
              SELECT s.*, row_number() OVER (PARTITION BY s.direction ORDER BY s.collected_at DESC,s.external_id DESC) AS position
              FROM vacancy.vacancy_snapshots s
              WHERE s.external_id IS NOT NULL AND s.direction IN ('analyst','csharp','qa')
                AND (@Direction='all' OR s.direction=@Direction) AND s.expected_count IS NOT NULL
                AND s.expected_count=(SELECT count(*) FROM vacancy.vacancies v WHERE v.snapshot_id=s.id AND v.payload IS NOT NULL)
            ), latest AS (SELECT * FROM complete WHERE position=1), candidates AS (
              SELECT v.external_id,v.title,v.payload,s.direction,s.collected_at
              FROM latest s JOIN vacancy.vacancies v ON v.snapshot_id=s.id AND v.payload IS NOT NULL
            ), unique_jobs AS (
              SELECT DISTINCT ON (external_id) external_id,title,payload,collected_at
              FROM candidates ORDER BY external_id,collected_at DESC,direction
            ), scoped AS (
              SELECT j.*,COALESCE(r.needs_review,false) AS needs_review,COALESCE(r.excluded,false) AS excluded,
                COALESCE(r.revision,0) AS revision,r.updated_at,
                COALESCE((j.payload->>'structureRecognized')::boolean,false) AS recognized,
                (SELECT jsonb_agg(d.direction ORDER BY d.direction) FROM
                  (SELECT DISTINCT c.direction FROM candidates c WHERE c.external_id=j.external_id) d) AS directions
              FROM unique_jobs j LEFT JOIN vacancy.review_state r ON r.external_id=j.external_id
              WHERE strpos(lower(j.title),lower(@Query))>0 OR strpos(lower(j.external_id),lower(@Query))>0
            ), filtered AS (
              SELECT * FROM scoped WHERE @Status='all' OR (@Status='review' AND needs_review)
                OR (@Status='excluded' AND excluded) OR (@Status='unrecognized' AND NOT recognized)
            ), page AS (
              SELECT * FROM filtered ORDER BY collected_at DESC,external_id LIMIT @PageSize OFFSET @Offset
            )
            SELECT jsonb_build_object('page',@Page,'pageSize',@PageSize,'total',(SELECT count(*) FROM filtered),
              'vacancies',(SELECT count(*) FROM scoped),'needsReview',(SELECT count(*) FROM scoped WHERE needs_review),
              'excluded',(SELECT count(*) FROM scoped WHERE excluded),'unrecognized',(SELECT count(*) FROM scoped WHERE NOT recognized),
              'snapshotCount',(SELECT count(*) FROM latest),
              'items',COALESCE((SELECT jsonb_agg(jsonb_build_object(
                'id',external_id,'title',title,'url',payload->>'url','directions',directions,
                'snapshotDate',collected_at AT TIME ZONE 'UTC','required',COALESCE(payload->'required','[]'::jsonb),
                'desired',COALESCE(payload->'desired','[]'::jsonb),'mentioned',COALESCE(payload->'mentioned','[]'::jsonb),
                'structureRecognized',recognized,'needsReview',needs_review,'excluded',excluded,
                'revision',revision,'updatedAt',updated_at) ORDER BY collected_at DESC,external_id) FROM page),'[]'::jsonb))::text
            """, new { Query = query.Query.Trim(), query.Direction, query.Status, query.Page, query.PageSize,
                Offset = (query.Page - 1) * query.PageSize }, cancellationToken: cancellation));
        var result = JsonSerializer.Deserialize<VacancyReviewPage>(json, Json)!;
        return result with { Items = result.Items.Select(item => item with { Url = SafeUrl(item.Url) }).ToArray() };
    }

    public async Task<VacancyReviewState> SaveAsync(string id, SaveVacancyReviewRequest request, Guid actor, CancellationToken cancellation)
    {
        if (!request.IsValid || string.IsNullOrWhiteSpace(id) || id.Length > 255 || id.Any(char.IsControl) || actor == Guid.Empty)
            throw new ArgumentException("Некорректные пометки вакансии.");
        await using var connection = await database.OpenConnectionAsync(cancellation);
        await using var transaction = await connection.BeginTransactionAsync(cancellation);
        // Also serialize first-time decisions, when no state row exists yet.
        await connection.ExecuteAsync(new("SELECT pg_advisory_xact_lock(hashtextextended(@Id,72619112502))",
            new { Id = id }, transaction, cancellationToken: cancellation));
        if (!await connection.ExecuteScalarAsync<bool>(new("SELECT EXISTS(SELECT 1 FROM vacancy.vacancies WHERE external_id=@Id AND payload IS NOT NULL)",
            new { Id = id }, transaction, cancellationToken: cancellation))) throw new VacancyReviewNotFoundException();
        var current = (await connection.QuerySingleOrDefaultAsync<StateRow>(new("""
            SELECT external_id AS Id,needs_review AS NeedsReview,excluded,revision,updated_at AS UpdatedAt
            FROM vacancy.review_state WHERE external_id=@Id FOR UPDATE
            """, new { Id = id }, transaction, cancellationToken: cancellation)))?.ToState() ?? new(id, false, false, 0, null);
        if (current.Revision != request.Revision) throw new VacancyReviewConflictException();
        if (current.NeedsReview == request.NeedsReview && current.Excluded == request.Excluded)
        {
            await transaction.CommitAsync(cancellation);
            return current;
        }
        var saved = (await connection.QuerySingleAsync<StateRow>(new("""
            INSERT INTO vacancy.review_state(external_id,needs_review,excluded,revision,updated_at,updated_by)
            VALUES (@Id,@NeedsReview,@Excluded,@Revision+1,now(),@Actor)
            ON CONFLICT(external_id) DO UPDATE SET needs_review=EXCLUDED.needs_review,excluded=EXCLUDED.excluded,
              revision=EXCLUDED.revision,updated_at=EXCLUDED.updated_at,updated_by=EXCLUDED.updated_by
            RETURNING external_id AS Id,needs_review AS NeedsReview,excluded,revision,updated_at AS UpdatedAt
            """, new { Id = id, request.NeedsReview, request.Excluded, request.Revision, Actor = actor }, transaction, cancellationToken: cancellation))).ToState();
        await connection.ExecuteAsync(new("""
            INSERT INTO vacancy.review_events(external_id,actor_id,needs_review,excluded,revision,reviewed_at)
            VALUES (@Id,@Actor,@NeedsReview,@Excluded,@Revision,@UpdatedAt)
            """, new { saved.Id, Actor = actor, saved.NeedsReview, saved.Excluded, saved.Revision, saved.UpdatedAt }, transaction, cancellationToken: cancellation));
        await transaction.CommitAsync(cancellation);
        return saved;
    }

    private static string? SafeUrl(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var value) &&
        value.Scheme is "http" or "https" && string.IsNullOrEmpty(value.UserInfo) ? value.AbsoluteUri : null;

    private sealed record StateRow(string Id, bool NeedsReview, bool Excluded, long Revision, DateTime UpdatedAt)
    {
        public VacancyReviewState ToState() => new(Id, NeedsReview, Excluded, Revision, new DateTimeOffset(DateTime.SpecifyKind(UpdatedAt, DateTimeKind.Utc)));
    }
}
