using System.Text;
using System.Text.RegularExpressions;
using System.Net;

namespace VacancyLevels;

public sealed record TitleLevel(string Level, string? Issue, string[] Levels, string Source);

// Shared, deterministic policy used for incoming events and legacy read projections.
// Only explicit grades are evidence. Years of experience never imply a grade.
public static partial class TitleLevelClassifier
{
    public const string Version = "hh-explicit-level-v2";
    private static readonly string[] Order = ["intern", "junior", "middle", "senior"];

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

    [GeneratedRegex(@"^\s*(?:уровень(?:\s+(?:позиции|квалификации|специалиста))?|грейд|grade|level|seniority)\s*[:=—–-]\s*(.+?)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GradeField();

    public static TitleLevel Classify(string? title, string? description = null)
    {
        var result = FromText(title, "title");
        if (result.Levels.Length > 0 || result.Issue is "negated-title-grade" or "invalid-title") return result;
        if (string.IsNullOrWhiteSpace(description) || description.Length > 256000) return result;
        try
        {
            // Read only labelled fields, never incidental mentions of colleagues or career growth.
            var text = Regex.Replace(description, @"<!--.*?-->|<(script|style)\b[^>]*>.*?</\1\s*>", " ",
                RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromMilliseconds(100));
            text = Regex.Replace(text, @"<br\s*/?>|</(?:p|div|li|h[1-6]|tr)>", "\n", RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
            text = WebUtility.HtmlDecode(Regex.Replace(text, "<[^>]+>", "", RegexOptions.None, TimeSpan.FromMilliseconds(100)));
            var grades = new List<TitleLevel>();
            foreach (var line in text.Split('\n'))
            {
                var match = GradeField().Match(line);
                if (!match.Success) continue;
                var value = match.Groups[1].Value.Trim().TrimEnd('.', ';');
                if (value.Length > 120) continue;
                var tokens = Words().Matches(value.Normalize(NormalizationForm.FormKC).ToUpperInvariant()).Select(word => word.Value).ToArray();
                // A field must contain just a grade expression, e.g. Middle / Senior.
                if (tokens.Length == 0 || tokens.Any(word => !Grades.ContainsKey(word) && word is not ("OR" or "ИЛИ"))) continue;
                var grade = FromText(value, "description");
                if (grade.Levels.Length > 0) grades.Add(grade);
            }
            if (grades.Count == 0) return result;
            if (grades.Skip(1).Any(grade => !grade.Levels.SequenceEqual(grades[0].Levels)))
                return Unknown("conflicting-description-grades");
            return grades[0];
        }
        catch (Exception error) when (error is RegexMatchTimeoutException or ArgumentException) { return result; }
    }

    private static TitleLevel Unknown(string issue) => new("unspecified", issue, [], "unknown");
    private static TitleLevel FromText(string? title, string source)
    {
        if (string.IsNullOrWhiteSpace(title)) return Unknown("no-explicit-title-grade");
        if (title.Length > 500) return Unknown("invalid-title");
        string normalized;
        try { normalized = title.Normalize(NormalizationForm.FormKC).ToUpperInvariant(); }
        catch (ArgumentException) { return Unknown("invalid-title"); }

        var matches = Words().Matches(normalized);
        var words = matches.Select(match => match.Value).ToArray();
        var levels = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < words.Length; index++)
        {
            if (!Grades.TryGetValue(words[index], out var level)) continue;
            if (index > 0 && words[index - 1] is "НЕ" or "NOT" or "NON" or "PRE")
                return Unknown("negated-title-grade");
            levels.Add(level);
        }
        // A written range includes the intermediate grade; slash-separated options do not.
        for (var index = 1; index < matches.Count; index++)
        {
            if (!Grades.TryGetValue(words[index - 1], out var first) || !Grades.TryGetValue(words[index], out var last)) continue;
            var separator = normalized[(matches[index - 1].Index + matches[index - 1].Length)..matches[index].Index].Trim();
            if (separator is not ("-" or "–" or "—")) continue;
            var start = Math.Min(Array.IndexOf(Order, first), Array.IndexOf(Order, last));
            var end = Math.Max(Array.IndexOf(Order, first), Array.IndexOf(Order, last));
            foreach (var level in Order[start..(end + 1)]) levels.Add(level);
        }
        var ordered = Order.Where(levels.Contains).ToArray();
        return levels.Count switch
        {
            1 => new(ordered[0], null, ordered, source),
            0 => Unknown("no-explicit-title-grade"),
            _ => new("unspecified", "multiple-explicit-grades", ordered, source)
        };
    }
}
