using System.Text.Json;
using Dapper;
using Npgsql;

namespace VacancyService.Infrastructure.Repositories;

public sealed class CollectionProgressRepository(NpgsqlDataSource database)
{
    public async Task<JsonElement> GetAsync(Guid? snapshotId, CancellationToken cancellation)
    {
        await using var connection = await database.OpenConnectionAsync(cancellation);
        var json = await connection.QuerySingleAsync<string>(new("""
            WITH counts AS (
              SELECT s.external_id,s.direction,s.collected_at,s.expected_count,
                (SELECT count(*)::int FROM vacancy.vacancies v WHERE v.snapshot_id=s.id AND v.payload IS NOT NULL) AS received
              FROM vacancy.vacancy_snapshots s WHERE s.external_id IS NOT NULL
                AND (@Snapshot::uuid IS NULL OR s.external_id=@Snapshot::uuid)
            ), selected AS (
              SELECT DISTINCT ON(direction) * FROM counts
              WHERE @Snapshot::uuid IS NOT NULL OR expected_count=received
              ORDER BY direction,collected_at DESC,external_id DESC
            ) SELECT COALESCE(jsonb_agg(jsonb_build_object('snapshotId',external_id,'direction',direction,
              'collectedAt',collected_at,'expected',expected_count,'received',received,
              'complete',expected_count IS NOT NULL AND expected_count=received) ORDER BY direction),'[]'::jsonb)::text FROM selected
            """, new { Snapshot = snapshotId }, cancellationToken: cancellation));
        return JsonSerializer.Deserialize<JsonElement>(json);
    }
}
