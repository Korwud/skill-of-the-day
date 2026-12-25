using System.Net.Http.Json;
using System.Text.Json;
using VacancyCollectorService.Application.Models;

namespace VacancyCollectorService.Infrastructure.Clients;

public interface ICollectionProgressClient
{
    Task<SnapshotProgress[]> GetAsync(Guid? snapshotId, CancellationToken cancellation);
}
public sealed class CollectionProgressUnavailableException : Exception;
public sealed class CollectionProgressClient(HttpClient client) : ICollectionProgressClient
{
    public async Task<SnapshotProgress[]> GetAsync(Guid? snapshotId, CancellationToken cancellation)
    {
        try
        {
            using var response = await client.GetAsync("vacancies/snapshots/progress" + (snapshotId is { } id ? "?snapshotId=" + id : ""), cancellation);
            response.EnsureSuccessStatusCode();
            var data = await response.Content.ReadFromJsonAsync<SnapshotProgress[]>(cancellation);
            if (data is null || data.Length > 10 || data.Any(item => item is null || item.SnapshotId == Guid.Empty ||
                item.Direction is not ("analyst" or "csharp" or "qa") || item.Received < 0 || item.Expected < 0 ||
                item.Complete != (item.Expected is not null && item.Expected == item.Received)) ||
                data.Select(item => item.Direction).Distinct().Count() != data.Length ||
                snapshotId is { } expected && data.Any(item => item.SnapshotId != expected))
                throw new CollectionProgressUnavailableException();
            return data;
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or TaskCanceledException)
        { cancellation.ThrowIfCancellationRequested(); throw new CollectionProgressUnavailableException(); }
    }
}
