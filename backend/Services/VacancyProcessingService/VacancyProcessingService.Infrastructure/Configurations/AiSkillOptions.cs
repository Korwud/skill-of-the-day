namespace VacancyProcessingService.Infrastructure.Configurations;

public sealed class AiSkillOptions
{
    public const string Model = "glm-4.7-flash";
    public bool Enabled { get; set; }
    public string ApiKey { get; set; } = "";
    public int MaxDailyCalls { get; set; } = 50;
    public int TimeoutSeconds { get; set; } = 30;
    public int MaxDescriptionChars { get; set; } = 16000;
    public string CacheDirectory { get; set; } = "/var/lib/skill-day/ai-skills";

    public void Validate(bool requireKey = false)
    {
        if (MaxDailyCalls is < 1 or > 100 || TimeoutSeconds is < 5 or > 120 || MaxDescriptionChars is < 100 or > 32000 ||
            !Path.IsPathFullyQualified(CacheDirectory)) throw new InvalidOperationException("Invalid AiSkills limits or cache directory.");
        if ((Enabled || requireKey) && (string.IsNullOrWhiteSpace(ApiKey) || ApiKey.Any(char.IsWhiteSpace)))
            throw new InvalidOperationException("Set ZAI_API_KEY in the local environment before enabling the AI pilot.");
    }
}
