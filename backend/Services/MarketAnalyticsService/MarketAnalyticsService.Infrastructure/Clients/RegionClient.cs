using System.Net.Http.Json;
using MarketAnalyticsService.Application.Interfaces;
using MarketAnalyticsService.Domain.Dto;

namespace MarketAnalyticsService.Infrastructure.Clients;

public sealed class RegionClient(HttpClient httpClient) : IRegionClient
{
    public async Task<IEnumerable<RegionDto>> FetchRegions(CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync("areas", cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<List<RegionDto>>(cancellationToken)
            ?? throw new InvalidDataException("HH returned an empty dictionary document.");
    }
}
