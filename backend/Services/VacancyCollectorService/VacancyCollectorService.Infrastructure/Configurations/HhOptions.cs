namespace VacancyCollectorService.Infrastructure.Configurations;

public class HhOptions
{
    public const string SectionName = "Hh";

    public string BaseUrl { get; set; } = "https://api.hh.ru/";

    public string UserAgent { get; set; } = string.Empty;

    public string? Authorization { get; set; }
}