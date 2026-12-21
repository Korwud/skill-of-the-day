using System.Net.Http.Json;
using MarketAnalyticsService.Application.Interfaces;
using MarketAnalyticsService.Domain.Dto;

namespace MarketAnalyticsService.Infrastructure.Clients;

public sealed class DirectionClient(HttpClient httpClient) : IDirectionClient
{
    public async Task<DirectionApiDto> FetchDirections(CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync("professional_roles", cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<DirectionApiDto>(cancellationToken)
            ?? throw new InvalidDataException("HH returned an empty dictionary document.");
    }
}
