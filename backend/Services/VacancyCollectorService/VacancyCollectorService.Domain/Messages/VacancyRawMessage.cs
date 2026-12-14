using VacancyCollectorService.Domain.Dto;

namespace VacancyCollectorService.Domain.Messages;

public class VacancyRawMessage
{
    public string VacancyId { get; set; } = string.Empty;

    public string Direction { get; set; } = string.Empty;

    public DateTime CollectedAt { get; set; }

    public string Source { get; set; } = "hh.ru";

    public VacancyDto Vacancy { get; set; } = new();

    public VacancyDetailsDto Details { get; set; } = new();
}