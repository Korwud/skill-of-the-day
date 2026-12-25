using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using Dapper;
using Npgsql;
using SkillService.Application;
using SkillService.Domain;
using VacancyLevels;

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

        async Task<Dictionary<string, LookupRow>> ReadLookup()
        {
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
            return lookup;
        }
        var lookup = await ReadLookup();
        var automatic = message.Source == "hh.ru" && message.ClassifierVersion == "hh-key-skills-v1" &&
            message.DirectionRelevant == true && message.Title is { Length: > 0 and <= 500 } &&
            message.Directions is { Length: <= 64 } && message.Directions.All(role => role is { Length: > 0 and <= 64 }) &&
            DirectionClassifier.Classify(key.Direction, message.Title, message.Directions, message.KeySkills).Relevant;
        long catalogVersion = 0;
        var blocked = new HashSet<string>(StringComparer.Ordinal);
        if (automatic)
        {
            blocked = (await connection.QueryAsync<string>(new("SELECT normalized FROM skill.unrecognized_terms WHERE status='rejected'",
                transaction: transaction, cancellationToken: cancellation))).ToHashSet(StringComparer.Ordinal);
            var incoming = message.KeySkills.GroupBy(SkillTerms.Normalize, StringComparer.Ordinal)
                .Where(group => !lookup.ContainsKey(group.Key) && !blocked.Contains(group.Key))
                .Select(group => new SkillDefinition(
                    "hh-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(group.Key))).ToLowerInvariant()[..40],
                    System.Text.RegularExpressions.Regex.Replace(group.First().Normalize(NormalizationForm.FormKC).Trim(), @"\s+", " "),
                    [], [key.Direction], [])).ToArray();
            if (incoming.Length > 0)
            {
                var imported = await CatalogRepository.ImportInTransactionAsync(connection, transaction, new(1, incoming),
                    null, null, false, cancellation);
                catalogVersion = imported.Version;
                lookup = await ReadLookup();
                foreach (var skill in incoming)
                    await connection.ExecuteAsync(new("""
                        INSERT INTO skill.automatic_skill_sources(skill_id,snapshot,direction,vacancy_id)
                        VALUES (@Id,@Snapshot,@Direction,@VacancyId)
                        """, new { lookup[SkillTerms.Normalize(skill.Name)].Id, key.Snapshot, key.Direction, key.VacancyId },
                        transaction, cancellationToken: cancellation));
            }
            else catalogVersion = await connection.ExecuteScalarAsync<long>(new("SELECT version FROM skill.catalog_state WHERE id=1",
                transaction: transaction, cancellationToken: cancellation));
        }

        var resolved = new Dictionary<long, ResolvedSkill>();
        // First category wins: required > desired > mentioned, including aliases of the same ID.
        foreach (var (terms, category) in automatic ? new[] { (message.KeySkills, "required") } : new[]
        {
            (message.Required, "required"), (message.Desired, "desired"), (message.Mentioned, "mentioned")
        })
        foreach (var term in terms)
        {
            if (!lookup.TryGetValue(SkillTerms.Normalize(term), out var skill))
            {
                if (automatic) continue;
                throw new InvalidOperationException("Навык классификатора отсутствует в справочнике. Сообщение не подтверждено.");
            }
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
        foreach (var term in automatic ? [] : message.UnrecognizedTerms)
            if (!lookup.ContainsKey(SkillTerms.Normalize(term))) unknown.TryAdd(SkillTerms.Normalize(term), term.Trim());

        var issues = message.KeySkills.Length == 0 ? new[] { "no-key-skills" } :
            unknown.Count > 0 ? new[] { "unresolved-key-skills" } : Array.Empty<string>();
        var classification = automatic ? new KeySkillClassification(catalogVersion, issues.Length == 0,
            resolved.Values.Select(skill => skill.Code).Order(StringComparer.Ordinal).ToArray(), issues,
            unknown.Values.Order(StringComparer.Ordinal).ToArray()) : null;
        var resolution = new VacancySkillResolution(key.Snapshot, key.Direction, key.VacancyId,
            resolved.Values.OrderBy(skill => skill.Code, StringComparer.Ordinal).ToArray(), classification);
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
