using System.Data;
using System.Text.Json;
using Dapper;
using Npgsql;
using SkillService.Application;
using SkillService.Domain;

namespace SkillService.Infrastructure;

public sealed class UnrecognizedTermsRepository(NpgsqlDataSource database) : IUnrecognizedTermsRepository
{
    public async Task<UnrecognizedPage> ListAsync(UnrecognizedQuery query, CancellationToken cancellation)
    {
        query.Validate();
        await using var connection = await database.OpenConnectionAsync(cancellation);
        // Catalogue, counters and page belong to one consistent read, without blocking ingestion.
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellation);
        var catalog = await CatalogRepository.Read(connection, transaction, cancellation);
        var known = Lookup(catalog);
        var json = await connection.QuerySingleAsync<string>(new("""
            WITH scoped AS (
              SELECT t.id, t.term, count(DISTINCT i.vacancy_id) AS count,
                array_agg(DISTINCT i.direction ORDER BY i.direction) AS directions,
                CASE WHEN t.status='pending' AND t.normalized=ANY(@Known) THEN 'known' ELSE t.status END AS status,
                t.revision, s.code AS "skillCode", s.name AS "skillName",
                t.first_seen_at AS "firstSeenAt", max(i.processed_at) AS "lastSeenAt",
                t.reviewed_at AS "reviewedAt",
                (SELECT r.reason FROM skill.unrecognized_reviews r WHERE r.term_id=t.id ORDER BY r.revision DESC LIMIT 1) AS reason
              FROM skill.unrecognized_terms t
              JOIN skill.unrecognized_occurrences o ON o.term_id=t.id
              JOIN skill.vacancy_ingestions i ON i.id=o.ingestion_id
              LEFT JOIN skill.skills s ON s.id=t.skill_id
              WHERE (@Direction='all' OR i.direction=@Direction) AND strpos(t.normalized,@Query)>0
              GROUP BY t.id, s.code, s.name
            ), filtered AS (SELECT * FROM scoped WHERE @Status='all' OR status=@Status)
            SELECT jsonb_build_object(
              'catalogVersion',@Version, 'page',@Page, 'pageSize',@PageSize,
              'total',(SELECT count(*) FROM filtered),
              'pending',(SELECT count(*) FROM scoped WHERE status='pending'),
              'processed',(SELECT count(*) FROM scoped WHERE status IN ('linked','created','rejected')),
              'known',(SELECT count(*) FROM scoped WHERE status='known'),
              'occurrences',COALESCE((SELECT sum(count) FROM filtered),0),
              'items',COALESCE((SELECT jsonb_agg(to_jsonb(p) ORDER BY p.count DESC,p.id) FROM
                (SELECT * FROM filtered ORDER BY count DESC,id LIMIT @PageSize OFFSET @Offset) p),'[]'::jsonb)
            )::text
            """, new { Known = known.Keys.ToArray(), Query = SkillTerms.Normalize(query.Query), query.Status,
                query.Direction, query.Page, query.PageSize, Offset = (query.Page - 1) * query.PageSize,
                Version = catalog.Version }, transaction, cancellationToken: cancellation));
        var page = JsonSerializer.Deserialize<UnrecognizedPage>(json, CatalogImport.Json)!;
        return page with { Items = page.Items.Select(item => item.Status == "known" &&
            known.TryGetValue(SkillTerms.Normalize(item.Term), out var skill)
                ? item with { SkillCode = skill.Code, SkillName = skill.Name } : item).ToArray() };
    }

    public Task<TermReviewResult> LinkAsync(long id, LinkTermRequest request, Guid actor, CancellationToken cancellation)
    {
        if (string.IsNullOrWhiteSpace(request.SkillCode) || request.SkillCode.Length > 64)
            throw Invalid("skillCode", "Выберите существующий навык.");
        return Review(id, request.Revision, request.CatalogVersion, "linked", request.SkillCode, null, null, actor, cancellation);
    }

    public Task<TermReviewResult> CreateAsync(long id, CreateTermRequest request, Guid actor, CancellationToken cancellation)
    {
        if (request.Skill is null) throw Invalid("skill", "Заполните новый навык.");
        CatalogImport.Validate(new(1, [request.Skill]));
        return Review(id, request.Revision, request.CatalogVersion, "created", null, request.Skill, null, actor, cancellation);
    }

    public Task<TermReviewResult> RejectAsync(long id, RejectTermRequest request, Guid actor, CancellationToken cancellation)
    {
        if (request.Reason is { } reason && (reason.Length > 500 || reason.Any(char.IsControl)))
            throw Invalid("reason", "Причина: до 500 символов без управляющих символов.");
        return Review(id, request.Revision, null, "rejected", null, null, request.Reason?.Trim(), actor, cancellation);
    }

    private async Task<TermReviewResult> Review(long id, long revision, long? expectedVersion, string action,
        string? skillCode, SkillDefinition? definition, string? reason, Guid actor, CancellationToken cancellation)
    {
        if (id < 1 || revision < 0 || expectedVersion is < 0)
            throw Invalid("revision", "Проверьте запись и её версию.");
        await using var connection = await database.OpenConnectionAsync(cancellation);
        await using var transaction = await connection.BeginTransactionAsync(cancellation);
        // Same order as ingestion/import. Two admins cannot both decide on one pending term.
        await connection.ExecuteAsync(new("SELECT pg_advisory_xact_lock(72619112501)", transaction: transaction, cancellationToken: cancellation));
        var term = await connection.QuerySingleOrDefaultAsync<PendingRow>(new("""
            SELECT id, normalized, term, status, revision FROM skill.unrecognized_terms WHERE id=@Id FOR UPDATE
            """, new { Id = id }, transaction, cancellationToken: cancellation)) ?? throw new UnrecognizedTermNotFoundException();
        if (term.Status != "pending" || term.Revision != revision)
            throw new CatalogConflictException("Запись уже обработана или изменена. Обновите накопитель.");
        var catalog = await CatalogRepository.Read(connection, transaction, cancellation);
        if (expectedVersion is { } expected && expected != catalog.Version)
            throw new CatalogConflictException("Справочник изменён. Обновите накопитель и повторите выбор навыка.");

        SkillDefinition? target = null;
        var version = catalog.Version;
        if (action == "rejected")
        {
            if (Lookup(catalog).ContainsKey(term.Normalized))
                throw new CatalogConflictException("Запись уже распознаётся справочником. Обновите накопитель.");
        }
        else
        {
            if (action == "linked")
                target = catalog.Skills.SingleOrDefault(skill => skill.Code == skillCode)
                    ?? throw Invalid("skillCode", "Навык не найден в справочнике.");
            else
            {
                target = definition!;
                if (catalog.Skills.Any(skill => skill.Code == target.Code))
                    throw new CatalogConflictException("Код уже используется. Выберите другой код или свяжите запись с существующим навыком.");
            }
            // The raw spelling must resolve on the next collection, even if the administrator edits its name.
            if (!target.Synonyms.Prepend(target.Name).Prepend(target.Code).Any(value => SkillTerms.Normalize(value) == term.Normalized))
                target = target with { Synonyms = [.. target.Synonyms, term.Term] };
            var imported = await CatalogRepository.ImportInTransactionAsync(connection, transaction,
                new(1, [target]), catalog.Version, actor, false, cancellation);
            version = imported.Version;
        }

        var next = await connection.QuerySingleAsync<long>(new("""
            UPDATE skill.unrecognized_terms SET status=@Action, revision=revision+1,
              skill_id=(SELECT id FROM skill.skills WHERE code=@SkillCode), reviewed_at=now()
            WHERE id=@Id RETURNING revision
            """, new { Action = action, SkillCode = target?.Code, Id = id }, transaction, cancellationToken: cancellation));
        await connection.ExecuteAsync(new("""
            INSERT INTO skill.unrecognized_reviews(term_id,action,actor_id,skill_code,skill_name,reason,catalog_version,revision)
            VALUES (@Id,@Action,@Actor,@SkillCode,@SkillName,@Reason,@Version,@Revision)
            """, new { Id = id, Action = action, Actor = actor, SkillCode = target?.Code,
                SkillName = target?.Name, Reason = reason, Version = version, Revision = next }, transaction, cancellationToken: cancellation));
        await transaction.CommitAsync(cancellation);
        return new(id, action, next, version, target?.Code);
    }

    private static Dictionary<string, SkillDefinition> Lookup(CatalogSnapshot catalog)
    {
        var result = new Dictionary<string, SkillDefinition>(StringComparer.Ordinal);
        foreach (var skill in catalog.Skills)
            foreach (var term in skill.Synonyms.Prepend(skill.Name).Prepend(skill.Code))
                result[SkillTerms.Normalize(term)] = skill;
        return result;
    }

    private static CatalogValidationException Invalid(string field, string message) => new(new() { [field] = [message] });
    private sealed record PendingRow(long Id, string Normalized, string Term, string Status, long Revision);
}
