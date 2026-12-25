using System.Text.Json;
using Dapper;
using Npgsql;
using SkillService.Application;

namespace SkillService.Infrastructure;

public sealed class VacancySkillsRepository(NpgsqlDataSource database) : IVacancySkillsRepository
{
    public async Task<VacancySkillResolution?> ResolveAsync(VacancySkillKey key, CancellationToken cancellation)
    {
        key.Validate();
        await using var connection = await database.OpenConnectionAsync(cancellation);
        var json = await connection.QuerySingleOrDefaultAsync<string>(new("""
            SELECT resolution::text FROM skill.vacancy_ingestions
            WHERE snapshot=@Snapshot AND direction=@Direction AND vacancy_id=@VacancyId
            """, key, cancellationToken: cancellation));
        return json is null ? null : JsonSerializer.Deserialize<VacancySkillResolution>(json, CatalogImport.Json);
    }

    public async Task IngestAsync(VacancySkillsMessage message, CancellationToken cancellation)
    {
        message.Validate();
        var key = message.Key;
        await using var connection = await database.OpenConnectionAsync(cancellation);
        await using var transaction = await connection.BeginTransactionAsync(cancellation);
        // Same lock as catalog import: aliases/IDs cannot change halfway through ingestion.
        await connection.ExecuteAsync(new("SELECT pg_advisory_xact_lock(72619112501)", transaction: transaction, cancellationToken: cancellation));
        if (await connection.ExecuteScalarAsync<bool>(new("""
            SELECT EXISTS(SELECT 1 FROM skill.vacancy_ingestions
              WHERE snapshot=@Snapshot AND direction=@Direction AND vacancy_id=@VacancyId)
            """, key, transaction, cancellationToken: cancellation))) return;

        var rows = await connection.QueryAsync<LookupRow>(new("""
            SELECT id, code, name AS term FROM skill.skills
            UNION ALL SELECT s.id, s.code, a.synonym AS term
              FROM skill.skills s JOIN skill.skill_synonyms a ON a.skill_id=s.id
            UNION ALL SELECT id, code, code AS term FROM skill.skills
            """, transaction: transaction, cancellationToken: cancellation));
        var lookup = new Dictionary<string, LookupRow>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var normalized = SkillTerms.Normalize(row.Term);
            if (lookup.TryGetValue(normalized, out var owner) && owner.Id != row.Id)
                throw new InvalidOperationException("Неоднозначный справочник: название/синоним совпадает с другим кодом.");
            lookup[normalized] = row;
        }

        var resolved = new Dictionary<long, ResolvedSkill>();
        // First category wins: required > desired > mentioned, including aliases of the same ID.
        foreach (var (terms, category) in new[]
        {
            (message.Required, "required"), (message.Desired, "desired"), (message.Mentioned, "mentioned")
        })
        foreach (var term in terms)
        {
            if (!lookup.TryGetValue(SkillTerms.Normalize(term), out var skill))
                throw new InvalidOperationException("Навык классификатора отсутствует в справочнике. Сообщение не подтверждено.");
            resolved.TryAdd(skill.Id, new(skill.Id, skill.Code, category));
        }

        var unknown = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var term in message.KeySkills)
        {
            var normalized = SkillTerms.Normalize(term);
            if (lookup.TryGetValue(normalized, out var skill))
                resolved.TryAdd(skill.Id, new(skill.Id, skill.Code, "mentioned"));
            else unknown.TryAdd(normalized, term.Trim());
        }
        foreach (var term in message.UnrecognizedTerms)
            if (!lookup.ContainsKey(SkillTerms.Normalize(term))) unknown.TryAdd(SkillTerms.Normalize(term), term.Trim());

        var resolution = new VacancySkillResolution(key.Snapshot, key.Direction, key.VacancyId,
            resolved.Values.OrderBy(skill => skill.Code, StringComparer.Ordinal).ToArray());
        var ingestionId = await connection.QuerySingleAsync<long>(new("""
            INSERT INTO skill.vacancy_ingestions(snapshot, direction, vacancy_id, resolution)
            VALUES (@Snapshot, @Direction, @VacancyId, CAST(@Resolution AS jsonb)) RETURNING id
            """, new { key.Snapshot, key.Direction, key.VacancyId, Resolution = JsonSerializer.Serialize(resolution, CatalogImport.Json) },
            transaction, cancellationToken: cancellation));
        foreach (var (normalized, term) in unknown)
        {
            await connection.ExecuteAsync(new("""
                WITH candidate AS (
                  INSERT INTO skill.unrecognized_terms(normalized, term) VALUES (@Normalized, @Term)
                  ON CONFLICT(normalized) DO UPDATE SET
                    status=CASE WHEN skill.unrecognized_terms.status IN ('linked','created') THEN 'pending' ELSE skill.unrecognized_terms.status END,
                    revision=skill.unrecognized_terms.revision + CASE WHEN skill.unrecognized_terms.status IN ('linked','created') THEN 1 ELSE 0 END,
                    skill_id=CASE WHEN skill.unrecognized_terms.status IN ('linked','created') THEN NULL ELSE skill.unrecognized_terms.skill_id END,
                    reviewed_at=CASE WHEN skill.unrecognized_terms.status IN ('linked','created') THEN NULL ELSE skill.unrecognized_terms.reviewed_at END
                  RETURNING id)
                INSERT INTO skill.unrecognized_occurrences(ingestion_id, term_id) SELECT @IngestionId, id FROM candidate
                """, new { Normalized = normalized, Term = term, IngestionId = ingestionId }, transaction, cancellationToken: cancellation));
        }
        await transaction.CommitAsync(cancellation);
    }

    private sealed record LookupRow(long Id, string Code, string Term);
}
