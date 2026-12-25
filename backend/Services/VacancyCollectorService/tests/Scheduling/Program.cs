using System.Net;
using Dapper;
using FluentMigrator.Runner;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using VacancyCollectorService.Application.Exceptions;
using VacancyCollectorService.Application.Interfaces;
using VacancyCollectorService.Application.Models;
using VacancyCollectorService.Application.Options;
using VacancyCollectorService.Infrastructure;
using VacancyCollectorService.Infrastructure.Clients;
using VacancyCollectorService.Infrastructure.Migrations;

var connectionString = Environment.GetEnvironmentVariable("COLLECTOR_TEST_CONNECTION") ?? throw new Exception("Test DB is required");
await using var database = NpgsqlDataSource.Create(connectionString);
var services = new ServiceCollection().AddFluentMigratorCore().ConfigureRunner(runner => runner.AddPostgres()
    .WithGlobalConnectionString(connectionString).ScanIn(typeof(CollectionHistory).Assembly).For.Migrations()).BuildServiceProvider();
using (var scope = services.CreateScope()) { var migration = scope.ServiceProvider.GetRequiredService<IMigrationRunner>(); migration.MigrateUp(); migration.MigrateUp(); }
var store = new CollectionStore(database);
var clock = new Clock();
var source = new Progress(clock);
var collector = new Collector();
var options = new CollectorOptions { Professions = ["analyst", "csharp", "qa"] };
CollectionCoordinator Create() => new(store, source, collector, options, clock, NullLogger<CollectionCoordinator>.Instance);
var coordinator = Create();
var passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception(name); passed++; Console.WriteLine("PASS " + name); }
async Task Reset()
{
    await using var connection = await database.OpenConnectionAsync(); await connection.ExecuteAsync("TRUNCATE collector.runs");
    clock.Reset(); source.Reset(); collector.Reset(); options.ScheduledCollection = true;
}
Check((await store.HistoryAsync(default)).Length == 0, "fresh migration has no fake collection history");
var initial = await coordinator.StatusAsync(default);
Check(initial.LastSuccessfulAt == clock.GetUtcNow().AddDays(-2) && initial.NextRunAt == clock.GetUtcNow().AddDays(3), "existing slices anchor the five-day schedule");
await Create().TickAsync(default);
Check(collector.Calls == 0, "restarting the scheduler does not recollect fresh snapshots");
clock.Advance(TimeSpan.FromDays(3));
await coordinator.TickAsync(default);
var state = await coordinator.StatusAsync(default);
Check(collector.Calls == 1 && state.Active?.Status == "processing", "a due schedule collects once and waits for downstream persistence");
var firstId = state.Active!.Id;
Check(collector.Snapshot == firstId, "run ID is the same snapshot ID published to Kafka");
await Create().TickAsync(default);
Check(collector.Calls == 1 && (await coordinator.StatusAsync(default)).Active?.Id == firstId, "restarting during processing resumes the same run");
source.Ready = true;
source.ReadyCount = 2;
await Create().TickAsync(default);
Check((await coordinator.StatusAsync(default)).Active?.Status == "processing", "two ready directions cannot substitute for all three completed slices");
source.ReadyCount = 3;
await Create().TickAsync(default);
state = await coordinator.StatusAsync(default);
Check(state.Active is null && state.History[0].Status == "succeeded" && state.NextRunAt == clock.GetUtcNow().AddDays(5), "only all persisted direction slices finish a run");
await Create().TickAsync(default);
Check(collector.Calls == 1, "success cannot trigger an immediate duplicate run");

await Reset(); options.ScheduledCollection = false;
var manual = await coordinator.RequestAsync(Guid.NewGuid(), default);
try { await coordinator.RequestAsync(Guid.NewGuid(), default); throw new Exception("duplicate queued"); }
catch (CollectionAlreadyRunningException) { Check(true, "database rejects duplicate manual queue requests"); }
collector.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
var first = coordinator.TickAsync(default);
await collector.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
await Create().TickAsync(default);
Check(collector.Calls == 1, "a second collector instance cannot run while the session lock is held");
collector.Gate.SetResult(); await first;
Check((await coordinator.StatusAsync(default)).Active?.Status == "processing", "manual runs execute with automatic scheduling disabled");
source.Ready = true; await coordinator.TickAsync(default);
Check((await coordinator.StatusAsync(default)).NextRunAt is null, "disabled scheduling stays disabled after manual success");

await Reset();
await store.EnqueueAsync("manual", Guid.NewGuid(), clock.GetUtcNow(), default);
collector.Error = new HttpRequestException("PRIVATE_TOKEN_MUST_NOT_LEAK", null, HttpStatusCode.Forbidden);
await coordinator.TickAsync(default);
state = await coordinator.StatusAsync(default);
Check(state.History[0].Status == "failed" && state.NextRunAt == clock.GetUtcNow().AddMinutes(15), "failed HH access retries in 15 minutes instead of five days");
Check(!state.History[0].Error!.Contains("PRIVATE_TOKEN") && state.History[0].Error!.Contains("HH"), "persisted errors do not expose exception messages or credentials");
clock.Advance(TimeSpan.FromMinutes(14)); await coordinator.TickAsync(default);
Check(collector.Calls == 1, "retry delay survives another scheduler tick");
collector.Error = null; clock.Advance(TimeSpan.FromMinutes(1)); await coordinator.TickAsync(default);
Check(collector.Calls == 2, "failed runs retry only after their persisted deadline");

await Reset();
var abandoned = await store.EnqueueAsync("scheduled", null, clock.GetUtcNow(), default);
await store.UpdateAsync(abandoned.Id, "collecting", clock.GetUtcNow(), default);
await Create().TickAsync(default);
Check((await coordinator.StatusAsync(default)).History[0].Status == "interrupted" && collector.Calls == 0, "an abandoned collector is recorded as interrupted after restart");

await Reset();
await store.EnqueueAsync("manual", null, clock.GetUtcNow(), default);
await coordinator.TickAsync(default);
clock.Advance(TimeSpan.FromMinutes(61)); await Create().TickAsync(default);
Check((await coordinator.StatusAsync(default)).History[0].Status == "failed", "stuck Kafka processing times out without reporting success");
Check(source.Baseline.All(item => item.Complete), "failed processing leaves previous complete snapshots intact");

await Reset(); source.Offline = true;
await coordinator.TickAsync(default);
state = await coordinator.StatusAsync(default);
Check(!state.SourceAvailable && state.NextRunAt is null && collector.Calls == 0, "unavailable snapshot status never triggers a blind collection");
await store.EnqueueAsync("manual", null, clock.GetUtcNow(), default); await coordinator.TickAsync(default);
Check(collector.Calls == 0 && (await coordinator.StatusAsync(default)).Active?.Status == "queued", "manual requests wait for storage to recover");
source.Offline = false; await coordinator.TickAsync(default);
Check(collector.Calls == 1, "queued work resumes after the snapshot service recovers");

await Reset(); collector.Result = new() { Failed = 1, Published = 2 };
await store.EnqueueAsync("manual", null, clock.GetUtcNow(), default); await coordinator.TickAsync(default);
state = await coordinator.StatusAsync(default);
Check(state.History[0].Status == "failed" && state.History[0].Failed == 1, "partial detail failures do not become successful runs");
await Reset();
await store.EnqueueAsync("manual", null, clock.GetUtcNow(), default);
collector.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
using (var shutdown = new CancellationTokenSource())
{
    var pending = coordinator.TickAsync(shutdown.Token);
    await collector.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
    shutdown.Cancel(); await pending;
    Check((await coordinator.StatusAsync(default)).History[0].Status == "interrupted", "graceful shutdown records interruption and releases the session lock");
}
await Reset();
await store.EnqueueAsync("manual", null, clock.GetUtcNow(), default);
collector.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
var lostLease = coordinator.TickAsync(default);
await collector.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
await using (var sql = await database.OpenConnectionAsync())
    await sql.ExecuteAsync("SELECT pg_terminate_backend(pid) FROM pg_locks WHERE locktype='advisory' AND pid<>pg_backend_pid()");
try { await lostLease.WaitAsync(TimeSpan.FromSeconds(15)); }
catch (NpgsqlException) { /* Disposing an already lost session can also report its connection failure. */ }
Check((await coordinator.StatusAsync(default)).History[0].Status == "failed", "loss of the advisory-lock session cancels the running collection");
Console.WriteLine($"RESULT {passed} scheduling checks passed");

sealed class Clock : TimeProvider
{
    private DateTimeOffset now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => now;
    public void Advance(TimeSpan value) => now += value;
    public void Reset() => now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
}
sealed class Progress(Clock clock) : ICollectionProgressClient
{
    public bool Ready, Offline;
    public int ReadyCount = 3;
    public SnapshotProgress[] Baseline { get; private set; } = [];
    public void Reset() { Ready = false; Offline = false; ReadyCount = 3; Baseline = new[] { "analyst", "csharp", "qa" }.Select(direction => new SnapshotProgress(Guid.NewGuid(), direction, clock.GetUtcNow().AddDays(-2), 2, 2, true)).ToArray(); }
    public Task<SnapshotProgress[]> GetAsync(Guid? id, CancellationToken token)
    {
        if (Baseline.Length == 0) Reset();
        if (Offline) throw new CollectionProgressUnavailableException();
        return Task.FromResult(id is null ? Baseline : Ready
            ? Baseline.Take(ReadyCount).Select(item => item with { SnapshotId = id.Value, CollectedAt = clock.GetUtcNow() }).ToArray() : []);
    }
}
sealed class Collector : IVacancyCollectionService
{
    public int Calls;
    public Guid? Snapshot;
    public Exception? Error;
    public CollectionResult Result = new() { Published = 6, TotalFound = 6 };
    public TaskCompletionSource? Gate;
    public TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Reset() { Calls = 0; Snapshot = null; Error = null; Gate = null; Entered = new(TaskCreationOptions.RunContinuationsAsynchronously); Result = new() { Published = 6, TotalFound = 6 }; }
    public async Task<CollectionResult> CollectAsync(CancellationToken token, Guid? id = null)
    { Calls++; Snapshot = id; Entered.TrySetResult(); if (Gate is not null) await Gate.Task.WaitAsync(token); if (Error is not null) throw Error; return Result; }
}
