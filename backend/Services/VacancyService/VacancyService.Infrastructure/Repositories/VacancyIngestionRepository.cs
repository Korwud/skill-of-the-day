using System.Text.Json;
using Dapper;
using Npgsql;
using VacancyService.Application.Dto;
using VacancyService.Application.Interfaces;
using VacancyService.Domain.Models;
using VacancyLevels;

namespace VacancyService.Infrastructure.Repositories;

public sealed class VacancyIngestionRepository(NpgsqlDataSource database) : IVacancyIngestionRepository
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task StoreAsync(VacancyProcessedMessage message, string direction, ResolvedVacancySkill[] skills, CancellationToken cancellation)
    {
        await using var connection = await database.OpenConnectionAsync(cancellation);
        await using var transaction = await connection.BeginTransactionAsync(cancellation);
        // Lock the snapshot row across replicas until its vacancy/marker is committed.
        var snapshotId = await connection.QuerySingleAsync<long>(new("""
            INSERT INTO vacancy.vacancy_snapshots(external_id, direction, collected_at)
            VALUES (@Snapshot, @Direction, @CollectedAt)
            ON CONFLICT (external_id, direction) DO UPDATE
              SET collected_at = LEAST(vacancy.vacancy_snapshots.collected_at, EXCLUDED.collected_at)
            RETURNING id
            """, new { message.Snapshot, Direction = direction, CollectedAt = message.CollectedAt.UtcDateTime },
            transaction, cancellationToken: cancellation));

        if (message.Type == "snapshot-completed")
        {
            var changed = await connection.ExecuteAsync(new("""
                UPDATE vacancy.vacancy_snapshots SET expected_count=@ExpectedVacancies
                WHERE id=@Id AND (expected_count IS NULL OR expected_count=@ExpectedVacancies)
                """, new { Id = snapshotId, message.ExpectedVacancies }, transaction, cancellationToken: cancellation));
            if (changed != 1) throw new ArgumentException("Повторный маркер среза содержит другое число вакансий.");
        }
        else
        {
            var sealedFull = await connection.ExecuteScalarAsync<bool>(new("""
                SELECT s.expected_count IS NOT NULL
                  AND s.expected_count <= (SELECT count(*) FROM vacancy.vacancies WHERE snapshot_id=s.id AND payload IS NOT NULL)
                  AND NOT EXISTS (SELECT 1 FROM vacancy.vacancies WHERE snapshot_id=s.id AND external_id=@VacancyId AND payload IS NOT NULL)
                FROM vacancy.vacancy_snapshots s WHERE s.id=@Id
                """, new { Id = snapshotId, message.VacancyId }, transaction, cancellationToken: cancellation));
            if (sealedFull) throw new ArgumentException("Завершённый срез уже содержит заявленное число вакансий.");
            var vacancyId = await connection.QuerySingleOrDefaultAsync<long?>(new("""
                INSERT INTO vacancy.vacancies(external_id, snapshot_id, direction_id, region_id,
                  title, employer, work_format, experience, published_at, description, url, payload, skills_resolved)
                VALUES (@VacancyId, @SnapshotId, @DirectionId, @RegionId, @Title, @Employer,
                  @WorkFormat, @Experience, @PublishedAt, @Description, @Url, CAST(@Payload AS jsonb), true)
                ON CONFLICT (snapshot_id, external_id) WHERE payload IS NOT NULL DO UPDATE
                  SET skills_resolved=true
                  WHERE NOT vacancy.vacancies.skills_resolved
                    AND vacancy.vacancies.payload=EXCLUDED.payload
                RETURNING id
                """, new
                {
                    message.VacancyId, SnapshotId = snapshotId,
                    DirectionId = long.TryParse(message.Directions?.FirstOrDefault(), out var role) ? (long?)role : null,
                    RegionId = long.TryParse(message.Area, out var area) ? (long?)area : null,
                    message.Title, message.Employer, message.WorkFormat, message.Experience,
                    PublishedAt = message.PublishedAt?.UtcDateTime, message.Description, Url = message.Url ?? string.Empty,
                    Payload = JsonSerializer.Serialize(message, Json)
                }, transaction, cancellationToken: cancellation));
            // Same transaction as the vacancy: consumers never observe a record without its links.
            // Replayed events leave the first persisted snapshot and its categories unchanged.
            if (vacancyId is { } id)
            {
                await connection.ExecuteAsync(new("DELETE FROM vacancy.vacancy_skills WHERE vacancy_id=@Id",
                    new { Id = id }, transaction, cancellationToken: cancellation));
                if (skills.Length > 0)
                    await connection.ExecuteAsync(new("""
                        INSERT INTO vacancy.vacancy_skills(vacancy_id, skill_id, category)
                        VALUES (@VacancyId, @SkillId, @Category)
                        """, skills.Select(skill => new { VacancyId = id, SkillId = skill.Id, skill.Category }),
                        transaction, cancellationToken: cancellation));
            }
        }
        await transaction.CommitAsync(cancellation);
    }

    public async Task<SnapshotDocument?> LatestAsync(string direction, CancellationToken cancellation)
        => (await HistoryAsync(direction, 1, cancellation)).FirstOrDefault();

    public async Task<SnapshotDocument[]> HistoryAsync(string direction, int limit, CancellationToken cancellation)
    {
        if (limit is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(limit));
        await using var connection = await database.OpenConnectionAsync(cancellation);
        // The marker may arrive before another Kafka partition. Publish only after all distinct
        // vacancies exist; read metadata and records in one MVCC snapshot.
        var documents = await connection.QueryAsync<string>(new("""
            SELECT jsonb_build_object('snapshotId', s.external_id, 'collectedAt', s.collected_at AT TIME ZONE 'UTC',
              'vacancies', COALESCE((SELECT jsonb_agg((v.payload - 'employer') ||
                  jsonb_build_object('excluded',COALESCE(r.excluded,false)) ORDER BY v.external_id)
                FROM vacancy.vacancies v LEFT JOIN vacancy.review_state r ON r.external_id=v.external_id
                WHERE v.snapshot_id=s.id AND v.payload IS NOT NULL), '[]'::jsonb))::text
            FROM vacancy.vacancy_snapshots s
            WHERE s.direction=@Direction AND s.external_id IS NOT NULL AND s.expected_count IS NOT NULL
              AND s.expected_count=(SELECT count(*) FROM vacancy.vacancies v WHERE v.snapshot_id=s.id AND v.payload IS NOT NULL)
            ORDER BY s.collected_at DESC, s.external_id DESC LIMIT @Limit
            """, new { Direction = direction, Limit = limit }, cancellationToken: cancellation));
        return documents.Select(json =>
        {
            var stored = JsonSerializer.Deserialize<StoredSnapshot>(json, Json)!;
            // Stored events stay immutable. Project the current policy from retained source fields;
            // descriptions are used internally and never included in the HTTP contract below.
            foreach (var message in stored.Vacancies)
            {
                if (message.LevelClassifierVersion is not null || message.Level == "unspecified")
                {
                    var level = TitleLevelClassifier.Classify(message.Title, message.Description);
                    message.Level = level.Level;
                    message.Levels = level.Levels;
                    message.LevelSource = level.Source;
                    message.LevelClassificationIssue = level.Issue;
                }
                else
                {
                    // Preserve levels explicitly assigned before the automatic classifier existed.
                    message.Levels = [message.Level];
                    message.LevelSource = "stored";
                }
                message.LevelClassifierVersion = TitleLevelClassifier.Version;
                var relevance = DirectionClassifier.Classify(direction, message.Title, message.Directions, message.KeySkills);
                message.DirectionRelevant = relevance.Relevant;
                message.DirectionClassifierVersion = DirectionClassifier.Version;
                message.DirectionClassificationIssue = relevance.Issue;
            }
            var versions = stored.Vacancies.Select(message => message.ClassifierVersion).Distinct().ToArray();
            var autoPolicy = versions.Contains("hh-key-skills-auto-v2") &&
                versions.All(version => version is "hh-key-skills-v1" or "hh-key-skills-auto-v2");
            return new SnapshotDocument(1, stored.SnapshotId, stored.CollectedAt, stored.Vacancies.Select(message =>
            new SnapshotVacancy(message.VacancyId, direction, message.Title, message.Level,
                string.IsNullOrWhiteSpace(message.Region) ? "Не указан" : message.Region, message.Remote,
                message.Required, message.Desired,
                message.Mentioned.Concat(message.StructureRecognized ? [] : message.KeySkills)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Take(64).ToArray(),
                SafeUrl(message.Url), message.StructureRecognized, message.Excluded,
                long.TryParse(message.Area, out var areaId) && areaId > 0 ? areaId.ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
                message.Levels, message.LevelSource, message.DirectionRelevant ?? false)).ToArray(),
                autoPolicy ? "hh-key-skills-auto-v2" : versions.Length == 1 ? versions[0] : null,
                autoPolicy ? stored.Vacancies.Max(message => message.CatalogVersion) :
                    stored.Vacancies.Select(message => message.CatalogVersion).Distinct().Count() == 1
                        ? stored.Vacancies[0].CatalogVersion : null,
                TitleLevelClassifier.Version, DirectionClassifier.Version);
        }).ToArray();
    }

    public async Task<bool> IsReadyAsync(CancellationToken cancellation)
    {
        await using var connection = await database.OpenConnectionAsync(cancellation);
        return await connection.ExecuteScalarAsync<bool>(new("""
            SELECT (SELECT count(*)=2 FROM information_schema.columns WHERE table_schema='vacancy'
              AND table_name='vacancies' AND column_name IN ('payload','skills_resolved'))
              AND to_regclass('vacancy.review_state') IS NOT NULL AND to_regclass('vacancy.review_events') IS NOT NULL
            """, cancellationToken: cancellation));
    }

    private static string? SafeUrl(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Scheme is "http" or "https" && string.IsNullOrEmpty(uri.UserInfo) ? uri.AbsoluteUri : null;

    private sealed record StoredSnapshot(string SnapshotId, DateTimeOffset CollectedAt, StoredVacancy[] Vacancies);
    private sealed class StoredVacancy : VacancyProcessedMessage { public bool Excluded { get; set; } }
}
