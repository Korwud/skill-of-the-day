using System.Text.Json;
using Dapper;
using Npgsql;
using VacancyCollectorService.Application.Exceptions;
using VacancyCollectorService.Application.Models;

namespace VacancyCollectorService.Infrastructure;

public sealed class CollectionStore(NpgsqlDataSource database)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const long LockId = 7284106301;

    public async Task<CollectionLease?> TryLockAsync(CancellationToken cancellation)
    {
        var connection = await database.OpenConnectionAsync(cancellation);
        try
        {
            if (await connection.ExecuteScalarAsync<bool>(new("SELECT pg_try_advisory_lock(@Id)", new { Id = LockId }, cancellationToken: cancellation)))
                return new(connection, LockId);
            await connection.DisposeAsync(); return null;
        }
        catch { await connection.DisposeAsync(); throw; }
    }

    public async Task<CollectionRun[]> HistoryAsync(CancellationToken cancellation)
    {
        await using var connection = await database.OpenConnectionAsync(cancellation);
        // Include the last success even if a long outage has produced many failed retries.
        var json = await connection.QuerySingleAsync<string>(new("""
            SELECT COALESCE(jsonb_agg(to_jsonb(r) ORDER BY r."createdAt" DESC),'[]'::jsonb)::text FROM (
              SELECT id,trigger,status,requested_by AS "requestedBy",created_at AS "createdAt",
                started_at AS "startedAt",updated_at AS "updatedAt",finished_at AS "finishedAt",
                published,total_found AS "totalFound",skipped,failed,error
              FROM collector.runs WHERE id IN (SELECT id FROM collector.runs ORDER BY created_at DESC LIMIT 20)
                OR id=(SELECT id FROM collector.runs WHERE status='succeeded' ORDER BY finished_at DESC LIMIT 1)
            ) r
            """, cancellationToken: cancellation));
        return JsonSerializer.Deserialize<CollectionRun[]>(json, Json)!;
    }

    public async Task<CollectionRun> EnqueueAsync(string trigger, Guid? actor, DateTimeOffset now, CancellationToken cancellation)
    {
        var id = Guid.NewGuid();
        await using var connection = await database.OpenConnectionAsync(cancellation);
        try
        {
            await connection.ExecuteAsync(new("""
                INSERT INTO collector.runs(id,trigger,status,requested_by,created_at,updated_at)
                VALUES (@Id,@Trigger,'queued',@Actor,@Now,@Now)
                """, new { Id = id, Trigger = trigger, Actor = actor, Now = now }, cancellationToken: cancellation));
        }
        catch (PostgresException error) when (error.SqlState == "23505") { throw new CollectionAlreadyRunningException(); }
        return (await HistoryAsync(cancellation)).Single(run => run.Id == id);
    }

    public async Task UpdateAsync(Guid id, string status, DateTimeOffset now, CancellationToken cancellation,
        string? error = null, CollectionResult? result = null)
    {
        await using var connection = await database.OpenConnectionAsync(cancellation);
        await connection.ExecuteAsync(new("""
            UPDATE collector.runs SET status=@Status,updated_at=@Now,error=@Error,
              started_at=CASE WHEN @Status='collecting' THEN @Now ELSE started_at END,
              finished_at=CASE WHEN @Status IN ('succeeded','failed','interrupted') THEN @Now ELSE NULL END,
              published=COALESCE(@Published,published),total_found=COALESCE(@TotalFound,total_found),
              skipped=COALESCE(@Skipped,skipped),failed=COALESCE(@Failed,failed)
            WHERE id=@Id
            """, new { Id = id, Status = status, Now = now, Error = error, result?.Published, result?.TotalFound, result?.Skipped, result?.Failed }, cancellationToken: cancellation));
    }
}

public sealed class CollectionLease(NpgsqlConnection connection, long lockId) : IAsyncDisposable
{
    public Task HeartbeatAsync(CancellationToken cancellation) => connection.ExecuteAsync(new("SELECT 1", cancellationToken: cancellation, commandTimeout: 5));
    public async ValueTask DisposeAsync()
    {
        try { await connection.ExecuteAsync(new("SELECT pg_advisory_unlock(@Id)", new { Id = lockId }, commandTimeout: 5)); }
        finally { await connection.DisposeAsync(); }
    }
}
