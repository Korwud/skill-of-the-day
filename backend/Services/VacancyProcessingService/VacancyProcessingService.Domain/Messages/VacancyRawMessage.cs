namespace VacancyProcessingService.Domain.Messages;

public class VacancyRawMessage
{
    public Guid Snapshot { get; set; }
    
    public string VacancyId { get; set; } = "";

    public string Direction { get; set; } = "";

    public DateTime CollectedAt { get; set; }

    public string Source { get; set; } = "hh.ru";

    public string VacancyJson { get; set; } = "";

    public string DetailsJson { get; set; } = "";
}