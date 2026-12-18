
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using VacancyCollectorService.Application.Interfaces;
using VacancyCollectorService.Application.Models;
using VacancyCollectorService.Domain.Dto;

namespace VacancyCollectorService.Infrastructure.Clients;

public class VacancyClient(HttpClient httpClient) : IVacancyClient
{
    private const string Endpoint = "vacancies";

    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    public async Task<VacancySearchResult> FetchGeneralVacancies(
        string profession,
        Dictionary<string, string?> queryParams,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(profession))
            throw new ArgumentException(
                "Профессия не может быть пустой.",
                nameof(profession));

        var url = QueryHelpers.AddQueryString(Endpoint, queryParams);

        using var response = await httpClient.GetAsync(url, cancellationToken);

        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(cancellationToken);

        using var document = JsonDocument.Parse(json);

        var data = JsonSerializer.Deserialize<VacancyAnswerDto>(
            json,
            JsonOptions);

        var rawVacancies = document.RootElement
            .GetProperty("items")
            .EnumerateArray()
            .Select(item => item.GetRawText())
            .ToList();

        return new VacancySearchResult
        {
            Data = data ?? new VacancyAnswerDto(),
            RawVacancies = rawVacancies
        };
    }

    public async Task<string?> FetchVacancyDetails(
        long vacancyId,
        CancellationToken cancellationToken)
    {
        if (vacancyId <= 0)
            throw new ArgumentOutOfRangeException(nameof(vacancyId));

        var url = $"{Endpoint}/{vacancyId}";

        using var response = await httpClient.GetAsync(url, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();

        return await response.Content.ReadAsStringAsync(cancellationToken);
    }
}
