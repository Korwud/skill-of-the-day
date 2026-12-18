using VacancyCollectorService.Application.Models;
using VacancyCollectorService.Domain.Dto;

namespace VacancyCollectorService.Application.Interfaces;

public interface IVacancyClient
{
    Task<VacancySearchResult> FetchGeneralVacancies(string profession, Dictionary<string, string?> queryParams, CancellationToken cancellationToken);

    Task<string?> FetchVacancyDetails(long vacancyId, CancellationToken cancellationToken);
}