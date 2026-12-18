using VacancyCollectorService.Domain.Dto;

namespace VacancyCollectorService.Application.Models;

public class VacancySearchResult
{
    public VacancyAnswerDto Data { get; set; } = new();

    public List<string> RawVacancies { get; set; } = [];
}