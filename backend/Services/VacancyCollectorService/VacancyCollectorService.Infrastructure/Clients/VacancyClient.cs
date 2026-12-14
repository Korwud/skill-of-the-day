using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.WebUtilities;
using VacancyCollectorService.Application.Interfaces;
using VacancyCollectorService.Domain.Dto;

namespace VacancyCollectorService.Infrastructure.Clients;

public class VacancyClient(HttpClient httpClient) : IVacancyClient
{
    private const string Endpoint = "vacancies";

    public async Task<VacancyAnswerDto> FetchGeneralVacancies(string profession, Dictionary<string, string?> queryParams, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(profession))
            throw new ArgumentException("Профессия не может быть пустой.", nameof(profession));

        var url = QueryHelpers.AddQueryString(Endpoint, queryParams);

        using var response = await httpClient.GetAsync(url, cancellationToken);

        response.EnsureSuccessStatusCode();

        var data = await response.Content.ReadFromJsonAsync<VacancyAnswerDto>(cancellationToken);

        return data ?? new VacancyAnswerDto();
    }

    public async Task<VacancyDetailsDto?> FetchVacancyDetails(long vacancyId, CancellationToken cancellationToken)
    {
        if (vacancyId <= 0)
            throw new ArgumentOutOfRangeException(nameof(vacancyId));

        var url = $"{Endpoint}/{vacancyId}";

        using var response = await httpClient.GetAsync(url, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<VacancyDetailsDto>(cancellationToken);
    }
}