using System.Net;
using Microsoft.Extensions.Logging;
using VacancyCollectorService.Application.Exceptions;
using VacancyCollectorService.Application.Interfaces;
using VacancyCollectorService.Application.Models;
using VacancyCollectorService.Application.Options;
using VacancyCollectorService.Infrastructure.Clients;

namespace VacancyCollectorService.Infrastructure;

public sealed class CollectionCoordinator(CollectionStore store, ICollectionProgressClient progress,
    IVacancyCollectionService collector, CollectorOptions options, TimeProvider clock, ILogger<CollectionCoordinator> logger)
{
    private string[] Directions => options.Professions.Select(DirectionFor).ToArray();
    internal static string DirectionFor(string value) => value switch
    {
        "Системный аналитик" or "analyst" => "analyst", "C# разработчик" or "csharp" => "csharp",
        "Тестировщик" or "qa" => "qa", _ => throw new InvalidOperationException("Unknown collection direction.")
    };
    private static bool Active(CollectionRun run) => run.Status is "queued" or "collecting" or "processing";
    private bool Complete(SnapshotProgress[] snapshots) => Directions.All(direction => snapshots.Any(item => item.Direction == direction && item.Complete));

    public async Task<CollectionStatus> StatusAsync(CancellationToken cancellation)
    {
        var history = await store.HistoryAsync(cancellation);
        var active = history.FirstOrDefault(Active);
        SnapshotProgress[] snapshots = [], completed = []; var available = true;
        try
        {
            var completedTask = progress.GetAsync(null, cancellation);
            var currentTask = active is not null ? progress.GetAsync(active.Id, cancellation) : completedTask;
            await Task.WhenAll(completedTask, currentTask);
            completed = await completedTask; snapshots = await currentTask;
        }
        catch (CollectionProgressUnavailableException) { available = false; }
        var lastSuccess = history.Where(run => run.Status == "succeeded").Select(run => run.FinishedAt).Max();
        // Existing complete slices anchor the first schedule after an upgrade/restart.
        if (Complete(completed))
        {
            var baseline = completed.Where(item => Directions.Contains(item.Direction)).Min(item => item.CollectedAt);
            if (lastSuccess is null || baseline > lastSuccess) lastSuccess = baseline;
        }
        DateTimeOffset? next = null;
        if (options.ScheduledCollection && active is null && available)
        {
            var last = history.FirstOrDefault();
            next = last?.Status is "failed" or "interrupted" ? last.FinishedAt!.Value.AddMinutes(options.RetryMinutes)
                : lastSuccess?.AddDays(options.IntervalDays) ?? clock.GetUtcNow();
        }
        return new(options.ScheduledCollection, options.IntervalDays, options.RetryMinutes, clock.GetUtcNow(),
            lastSuccess, next, active, history, snapshots, available);
    }

    public Task<CollectionRun> RequestAsync(Guid actor, CancellationToken cancellation) =>
        store.EnqueueAsync("manual", actor, clock.GetUtcNow(), cancellation);

    public async Task TickAsync(CancellationToken cancellation)
    {
        await using var lease = await store.TryLockAsync(cancellation);
        if (lease is null) return;
        var state = await StatusAsync(cancellation);
        var active = state.Active;
        if (active?.Status == "collecting")
        {
            // Owning this session lock proves that the previous worker no longer owns it.
            await store.UpdateAsync(active.Id, "interrupted", clock.GetUtcNow(), cancellation,
                "Сбор прерван перезапуском. Предыдущие завершённые срезы остаются доступны.");
            return;
        }
        if (active?.Status == "processing")
        {
            if (state.SourceAvailable && Complete(state.Snapshots))
                await store.UpdateAsync(active.Id, "succeeded", clock.GetUtcNow(), cancellation);
            else if (clock.GetUtcNow() - active.UpdatedAt >= TimeSpan.FromMinutes(options.ProcessingTimeoutMinutes))
                await store.UpdateAsync(active.Id, "failed", clock.GetUtcNow(), cancellation,
                    "Истекло время ожидания обработки. Проверьте Kafka, обработчик вакансий и сервис навыков. Предыдущие срезы сохранены.");
            return;
        }
        if (active is null)
        {
            if (state.NextRunAt is null || state.NextRunAt > clock.GetUtcNow()) return;
            try { active = await store.EnqueueAsync("scheduled", null, clock.GetUtcNow(), cancellation); }
            catch (CollectionAlreadyRunningException) { return; }
        }
        if (!state.SourceAvailable) return;
        await CollectAsync(active, lease, cancellation);
    }

    private async Task CollectAsync(CollectionRun run, CollectionLease lease, CancellationToken cancellation)
    {
        using var logScope = logger.BeginScope(new Dictionary<string, object> { ["CollectionId"] = run.Id });
        await store.UpdateAsync(run.Id, "collecting", clock.GetUtcNow(), cancellation);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(TimeSpan.FromMinutes(options.CollectionTimeoutMinutes));
        using var monitorCancellation = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
        var monitor = MonitorAsync();
        try
        {
            var result = await collector.CollectAsync(limit.Token, run.Id);
            await store.UpdateAsync(run.Id, result.Failed == 0 ? "processing" : "failed", clock.GetUtcNow(), cancellation,
                result.Failed == 0 ? null : "Не удалось загрузить часть вакансий. Незавершённые срезы не заменяют предыдущие.", result);
        }
        catch (Exception error)
        {
            logger.LogWarning("Collection {RunId} stopped: {ErrorType}", run.Id, error.GetType().Name);
            var text = cancellation.IsCancellationRequested ? "Сбор прерван остановкой сервиса. Предыдущие срезы сохранены."
                : error is OperationCanceledException ? "Истекло время сбора или потеряна блокировка. Предыдущие срезы сохранены."
                : error is HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized }
                    ? "HH отклонил доступ. Проверьте настройки приложения и токен."
                : "Сбор не завершён: источник данных или очередь недоступны. Предыдущие срезы сохранены.";
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await store.UpdateAsync(run.Id, cancellation.IsCancellationRequested ? "interrupted" : "failed", clock.GetUtcNow(), cleanup.Token, text);
        }
        finally
        {
            await monitorCancellation.CancelAsync();
            try { await monitor; } catch (OperationCanceledException) { }
        }
        async Task MonitorAsync()
        {
            try
            {
                while (true)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), monitorCancellation.Token);
                    await lease.HeartbeatAsync(monitorCancellation.Token);
                }
            }
            catch (Exception) when (!monitorCancellation.IsCancellationRequested)
            { await limit.CancelAsync(); }
        }
    }
}
