using System.Net.Http.Json;
using System.Text.Json;
using MarketAnalyticsService.Application.Interfaces;
using MarketAnalyticsService.Domain;

namespace MarketAnalyticsService.Infrastructure.Clients;

public sealed class HttpMarketSource(IHttpClientFactory clients) : IMarketSource
{
    private static readonly string[] Directions = ["analyst", "csharp", "qa"];
    private static readonly string[] Levels = ["unspecified", "intern", "junior", "middle", "senior"];
    private static bool ValidLevels(string[]? values) => values is null || values.Length <= 4 &&
        values.All(value => value is "intern" or "junior" or "middle" or "senior") && values.Distinct().Count() == values.Length;
    private static bool Term(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 255;
    private static bool Terms(string[]? values) => values is { Length: <= 64 } && values.All(Term);
    public Task<MarketSnapshot[]> HistoryAsync(string direction, CancellationToken cancellation) => Read<MarketSnapshot[]>("market-vacancies",
        "vacancies/snapshots/history?limit=3&direction=" + Uri.EscapeDataString(direction), snapshots => snapshots is { Length: <= 3 } &&
        snapshots.Select(snapshot => snapshot?.SnapshotId).Distinct().Count() == snapshots.Length &&
        snapshots.All(snapshot => snapshot is { SchemaVersion: 1, Vacancies.Length: <= 10000 } && Term(snapshot.SnapshotId) &&
            snapshot.CollectedAt > DateTimeOffset.UnixEpoch && snapshot.Vacancies.All(job => job is not null && Term(job.Id) &&
                job.Direction == direction && Levels.Contains(job.Level) && ValidLevels(job.Levels) && Term(job.Region) && Terms(job.Required) && Terms(job.Desired) && Terms(job.Mentioned)) &&
            snapshot.Vacancies.Select(job => job.Id).Distinct().Count() == snapshot.Vacancies.Length), cancellation);
    public Task<MarketCatalog> CatalogAsync(CancellationToken cancellation) => Read<MarketCatalog>("market-skills", "skills/catalog",
        catalog => catalog is { SchemaVersion: 1, Version: >= 0, Skills.Length: <= 10000 } && catalog.Skills.All(skill => skill is not null &&
            Term(skill.Code) && Term(skill.Name) && Terms(skill.Synonyms) && skill.Directions is not null && skill.Directions.All(Directions.Contains)) &&
            catalog.Skills.Select(skill => skill.Code).Distinct().Count() == catalog.Skills.Length &&
            catalog.Skills.Select(skill => skill.Name).Distinct().Count() == catalog.Skills.Length, cancellation);
    private async Task<T> Read<T>(string client, string path, Func<T?, bool> validate, CancellationToken cancellation)
    {
        try
        {
            using var response = await clients.CreateClient(client).GetAsync(path, cancellation);
            response.EnsureSuccessStatusCode();
            var value = await response.Content.ReadFromJsonAsync<T>(cancellation);
            if (!validate(value)) throw new MarketUnavailableException("Источник статистики вернул некорректные данные.");
            return value!;
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or TaskCanceledException)
        {
            cancellation.ThrowIfCancellationRequested();
            throw new MarketUnavailableException("Источник статистики временно недоступен. Повторите загрузку позже.");
        }
    }
}
