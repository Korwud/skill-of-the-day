using System.Net.Sockets;
using System.Text.Json;
using MarketAnalyticsService.Application.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MarketAnalyticsService.Infrastructure.Initialization;

public sealed record DictionaryInitializationStatus(long Regions, long Directions, bool RegionHierarchyReady)
{
    public bool Ready => Regions > 0 && Directions > 0 && RegionHierarchyReady;
}

public sealed class DictionaryInitializer(
    NpgsqlDataSource database,
    IServiceScopeFactory scopes,
    ILogger<DictionaryInitializer> logger)
{
    // Session lock spans the HTTP fetch and write. Other replicas recheck the
    // committed tables after acquiring it, so they do not fetch populated data.
    private const long LockId = 72619112502;

    public async Task<DictionaryInitializationStatus> StatusAsync(CancellationToken cancellation)
    {
        await using var connection = await database.OpenConnectionAsync(cancellation);
        return await ReadStatusAsync(connection, cancellation);
    }

    public async Task<bool> EnsureInitializedAsync(CancellationToken cancellation)
    {
        await using var connection = await database.OpenConnectionAsync(cancellation);
        await using var acquire = new NpgsqlCommand("SELECT pg_try_advisory_lock(@id)", connection);
        acquire.Parameters.AddWithValue("id", LockId);
        if (await acquire.ExecuteScalarAsync(cancellation) is not true) return false;

        try
        {
            var status = await ReadStatusAsync(connection, cancellation);
            if (status.Ready) return true;

            using var scope = scopes.CreateScope();
            if (status.Regions == 0 || !status.RegionHierarchyReady)
                await PopulateAsync("regions", () => scope.ServiceProvider.GetRequiredService<RegionService>().AddRegions(cancellation), cancellation);
            if (status.Directions == 0)
                await PopulateAsync("directions", () => scope.ServiceProvider.GetRequiredService<DirectionService>().SyncDirections(cancellation), cancellation);

            status = await ReadStatusAsync(connection, cancellation);
            logger.LogInformation("HH dictionary initialization {Status}: {Regions} regions, {Directions} professional roles, hierarchy ready {HierarchyReady}",
                status.Ready ? "ready" : "pending", status.Regions, status.Directions, status.RegionHierarchyReady);
            return status.Ready;
        }
        finally
        {
            // Release even when the host is stopping. Disposing the connection
            // also resets session state before it returns to the pool.
            await using var release = new NpgsqlCommand("SELECT pg_advisory_unlock(@id)", connection) { CommandTimeout = 5 };
            release.Parameters.AddWithValue("id", LockId);
            await release.ExecuteScalarAsync(CancellationToken.None);
        }
    }

    private async Task PopulateAsync(string dictionary, Func<Task> populate, CancellationToken cancellation)
    {
        logger.LogInformation("Initializing HH dictionary {Dictionary}", dictionary);
        try
        {
            await populate();
            logger.LogInformation("Initialized HH dictionary {Dictionary}", dictionary);
        }
        catch (Exception error) when (!cancellation.IsCancellationRequested && error is
            HttpRequestException or JsonException or InvalidDataException or NpgsqlException or SocketException or TimeoutException or OperationCanceledException)
        {
            // One unavailable source must not prevent the other dictionary from
            // being populated. Do not log request headers or database credentials.
            logger.LogWarning("HH dictionary {Dictionary} initialization failed ({ErrorType}); will retry",
                dictionary, error.GetType().Name);
        }
    }

    private static async Task<DictionaryInitializationStatus> ReadStatusAsync(NpgsqlConnection connection, CancellationToken cancellation)
    {
        await using var command = new NpgsqlCommand("""
            SELECT (SELECT count(*) FROM dictionary.regions),
                   (SELECT count(*) FROM dictionary.directions),
                   COALESCE((SELECT hierarchy_ready FROM dictionary.region_catalog_state WHERE id=1), false)
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellation);
        await reader.ReadAsync(cancellation);
        return new(reader.GetInt64(0), reader.GetInt64(1), reader.GetBoolean(2));
    }
}
