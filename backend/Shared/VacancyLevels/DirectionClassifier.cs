using System.Text;
using System.Text.RegularExpressions;

namespace VacancyLevels;

public sealed record DirectionRelevance(bool Relevant, string? Issue);

// Pure rules shared by processing and legacy projections. HH role IDs verified against
// https://api.hh.ru/professional_roles: 148 system analyst, 96 developer, 124 software tester.
public static partial class DirectionClassifier
{
    public const string Version = "hh-direction-v1";

    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?:[CС]\s*#|C\s*SHARP|СИ\s*ШАРП|\.NET|DOTNET|ASP\s*\.NET)(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DotNet();
    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?:QA|SDET|SOFTWARE\s+TEST(?:ER|ING)?|ТЕСТИРОВЩИК\p{L}*\s+(?:ПО|ПРОГРАММНОГО)|ТЕСТИРОВАНИ\p{L}*\s+(?:ПО|ПРОГРАММНОГО|(?:КЛИЕНТСКИХ\s+)?ПРИЛОЖЕНИ\p{L}*)|АВТОТЕСТ\p{L}*)(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SoftwareTesting();
    [GeneratedRegex(@"(?:СИСТЕМН\p{L}*\s+АНАЛИТИК\p{L}*|SYSTEMS?\s+ANALYST|АНАЛИТИК\p{L}*\s+(?:ИНФОРМАЦИОННЫХ\s+СИСТЕМ|СЕКТОРА\s+СИСТЕМНОГО\s+АНАЛИЗА|\(\s*СИСТЕМН\p{L}*))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SystemAnalyst();
    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?:UML|BPMN|REST|SOAP|API|DWH|ETL|ERP|1[CС]|СИСТЕМНЫЙ\s+АНАЛИЗ|АНАЛИЗ\s+ТРЕБОВАНИЙ|ПОСТАНОВКА\s+ЗАДАЧ\s+РАЗРАБОТЧИКАМ)(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SystemSkills();

    public static DirectionRelevance Classify(string direction, string title, IEnumerable<string>? roles, IEnumerable<string>? keySkills)
    {
        var code = direction.Trim().ToLowerInvariant() switch
        {
            "системный аналитик" => "analyst", "c# разработчик" => "csharp", "тестировщик" => "qa", var value => value
        };
        string normalized;
        try { normalized = title.Normalize(NormalizationForm.FormKC); }
        catch (ArgumentException) { return new(false, "invalid-title"); }
        var ids = (roles ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Take(65).ToHashSet(StringComparer.Ordinal);
        var stack = string.Join(" ", (keySkills ?? []).Take(64).Where(skill => skill is { Length: <= 255 }));
        var technology = DotNet().IsMatch(normalized) || DotNet().IsMatch(stack);
        var titleMatches = code switch
        {
            "analyst" => SystemAnalyst().IsMatch(normalized), "csharp" => technology,
            "qa" => SoftwareTesting().IsMatch(normalized), _ => false
        };
        if (ids.Count == 0) return new(titleMatches, titleMatches ? null : "missing-professional-role-and-title-evidence");
        var relevant = code switch
        {
            "analyst" => ids.Contains("148") || ids.Contains("150") && titleMatches ||
                ids.Overlaps(["10", "156", "96", "40"]) && titleMatches && SystemSkills().IsMatch(stack),
            "csharp" => ids.Overlaps(["96", "40"]) && technology,
            "qa" => ids.Contains("124") || ids.Overlaps(["96", "40"]) && titleMatches,
            _ => false
        };
        return new(relevant, relevant ? null : "professional-role-mismatch");
    }
}
