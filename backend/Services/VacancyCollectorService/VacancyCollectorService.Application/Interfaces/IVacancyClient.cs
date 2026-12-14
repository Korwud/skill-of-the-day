using VacancyCollectorService.Domain.Dto;

namespace VacancyCollectorService.Application.Interfaces;

public interface IVacancyClient
{
    Task<VacancyAnswerDto> FetchGeneralVacancies(string profession, Dictionary<string, string?> queryParams, CancellationToken cancellationToken);

    Task<VacancyDetailsDto?> FetchVacancyDetails(long vacancyId, CancellationToken cancellationToken);
}