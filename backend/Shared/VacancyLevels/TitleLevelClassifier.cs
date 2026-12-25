using System.Text;
using System.Text.RegularExpressions;

namespace VacancyLevels;

public sealed record TitleLevel(string Level, string? Issue);

// Shared, deterministic policy used for incoming events and legacy read projections.
// Experience ranges and descriptions are deliberately outside this policy's input.
public static partial class TitleLevelClassifier
{
    public const string Version = "hh-title-level-v1";

    private static readonly Dictionary<string, string> Grades = new(StringComparer.Ordinal)
    {
        ["INTERN"] = "intern", ["INTERNSHIP"] = "intern", ["TRAINEE"] = "intern",
        ["СТАЖЕР"] = "intern", ["СТАЖЁР"] = "intern", ["СТАЖИРОВКА"] = "intern",
        ["JUNIOR"] = "junior", ["JR"] = "junior", ["ДЖУН"] = "junior", ["ДЖУНИОР"] = "junior",
        ["МЛАДШИЙ"] = "junior", ["МЛАДШАЯ"] = "junior",
        ["MIDDLE"] = "middle", ["МИДЛ"] = "middle", ["МИДДЛ"] = "middle",
        ["SENIOR"] = "senior", ["SR"] = "senior", ["СЕНЬОР"] = "senior", ["СИНЬОР"] = "senior",
        ["СТАРШИЙ"] = "senior", ["СТАРШАЯ"] = "senior"
    };

    [GeneratedRegex(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    public static TitleLevel Classify(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return new("unspecified", "no-explicit-title-grade");
        if (title.Length > 500) return new("unspecified", "invalid-title");
        string normalized;
        try { normalized = title.Normalize(NormalizationForm.FormKC).ToUpperInvariant(); }
        catch (ArgumentException) { return new("unspecified", "invalid-title"); }

        var words = Words().Matches(normalized).Select(match => match.Value).ToArray();
        var levels = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < words.Length; index++)
        {
            if (!Grades.TryGetValue(words[index], out var level)) continue;
            if (index > 0 && words[index - 1] is "НЕ" or "NOT" or "NON" or "PRE")
                return new("unspecified", "negated-title-grade");
            levels.Add(level);
        }
        return levels.Count switch
        {
            1 => new(levels.Single(), null),
            0 => new("unspecified", "no-explicit-title-grade"),
            _ => new("unspecified", "ambiguous-title-grade")
        };
    }
}
