using System.Net.Http.Json;
using System.Text.Json;

namespace ProfileService.Api.Clients;

public sealed record RegionEntry(string Id, string Name, string? ParentId, string[] Ancestors, string[] Path);
public sealed record RegionCatalog(int SchemaVersion, long Version, RegionEntry[] Regions);
public sealed record RegionResolution(int SchemaVersion, long Version, string[] AreaIds, string[] Names, string[] Invalid);
public sealed class RegionCatalogUnavailableException : Exception { }

public sealed class RegionCatalogClient(HttpClient client)
{
    public async Task<RegionResolution> ResolveAsync(string[] regions, CancellationToken cancellation)
    {
        try
        {
            using var response = await client.PostAsJsonAsync("internal/regions/resolve", new { regions }, cancellation);
            response.EnsureSuccessStatusCode();
            var data = await response.Content.ReadFromJsonAsync<RegionResolution>(cancellation);
            if (data is not { SchemaVersion: 1, Version: >= 0, Invalid: not null } || data.Invalid.Length > 50)
                throw new RegionCatalogUnavailableException();
            return data;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException)
        { cancellation.ThrowIfCancellationRequested(); throw new RegionCatalogUnavailableException(); }
    }

    public async Task<RegionCatalog> GetAsync(CancellationToken cancellation)
    {
        try
        {
            using var response = await client.GetAsync("market/regions", cancellation);
            response.EnsureSuccessStatusCode();
            var data = await response.Content.ReadFromJsonAsync<RegionCatalog>(cancellation);
            if (data is not { SchemaVersion: 1, Version: >= 0, Regions.Length: > 0 and <= 50000 }) throw new RegionCatalogUnavailableException();
            return data;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException)
        { cancellation.ThrowIfCancellationRequested(); throw new RegionCatalogUnavailableException(); }
    }
}
