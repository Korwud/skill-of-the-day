using System.Text;
using System.Text.RegularExpressions;

namespace SkillService.Application;

// Service-owned subset of vacancies.processed. No reference to VacancyService assemblies.
public sealed class VacancySkillsMessage
{
    public string Type { get; set; } = "vacancy";
    public Guid Snapshot { get; set; }
    public string Direction { get; set; } = "";
    public string VacancyId { get; set; } = "";
    public string Source { get; set; } = "";
    public string? ClassifierVersion { get; set; }
    public bool? DirectionRelevant { get; set; }
    public string Title { get; set; } = "";
    public string[] Directions { get; set; } = [];
    public string[] Required { get; set; } = [];
    public string[] Desired { get; set; } = [];
    public string[] Mentioned { get; set; } = [];
    public string[] KeySkills { get; set; } = [];
    public string[] UnrecognizedTerms { get; set; } = [];

    public VacancySkillKey Key => new(Snapshot, SkillTerms.Direction(Direction), VacancyId);

    public void Validate()
    {
        Key.Validate();
        if (Type != "vacancy" || !Valid(Required) || !Valid(Desired) || !Valid(Mentioned) ||
            !Valid(KeySkills) || !Valid(UnrecognizedTerms))
            throw new ArgumentException("Некорректный контракт навыков вакансии.");
    }

    private static bool Valid(string[]? values) => values is { Length: <= 64 } &&
        values.All(value => !string.IsNullOrWhiteSpace(value) && value.Length <= 255 && !value.Any(char.IsControl));
}

public sealed record VacancySkillKey(Guid Snapshot, string Direction, string VacancyId)
{
    public void Validate()
    {
        if (Snapshot == Guid.Empty || !CatalogImport.DirectionCodes.Contains(Direction) ||
            string.IsNullOrWhiteSpace(VacancyId) || VacancyId.Length > 255)
            throw new ArgumentException("Укажите snapshot, direction и vacancyId.");
    }
}

public sealed record ResolvedSkill(long Id, string Code, string Category);
public sealed record KeySkillClassification(long CatalogVersion, bool StructureRecognized, string[] Required,
    string[] Issues, string[] UnrecognizedTerms, string ClassifierVersion = "hh-key-skills-auto-v2");
public sealed record VacancySkillResolution(Guid Snapshot, string Direction, string VacancyId, ResolvedSkill[] Skills,
    KeySkillClassification? Classification = null);

public interface IVacancySkillsRepository
{
    Task IngestAsync(VacancySkillsMessage message, CancellationToken cancellation);
    Task<VacancySkillResolution?> ResolveAsync(VacancySkillKey key, CancellationToken cancellation);
}

public static partial class SkillTerms
{
    public static string Normalize(string value) => Whitespace().Replace(value.Normalize(NormalizationForm.FormKC).Trim(), " ").ToUpperInvariant();

    public static string Direction(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "analyst" or "системный аналитик" => "analyst",
        "csharp" or "c# разработчик" => "csharp",
        "qa" or "тестировщик" => "qa",
        _ => ""
    };

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
