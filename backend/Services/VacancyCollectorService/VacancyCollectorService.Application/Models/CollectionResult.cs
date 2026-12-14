namespace VacancyCollectorService.Application.Models;

public class CollectionResult
{
    public int TotalFound { get; set; }

    public int Published { get; set; }

    public int Skipped { get; set; }

    public int Failed { get; set; }
}