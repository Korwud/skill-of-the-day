using System.Text;
using System.Text.RegularExpressions;

namespace VacancyProcessingService.Domain.Classification;

// HTTP DTOs are owned by this service; no project or database dependency on SkillService.
public sealed record ClassifierSkill(string Code, string Name, string[] Synonyms);
public sealed record ClassifierCatalog(int SchemaVersion, long Version, ClassifierSkill[] Skills);
public sealed record SkillOccurrence(string Code, int Index, int Length);

public sealed class SkillDictionary
{
    private readonly Dictionary<string, string> owners = new(StringComparer.Ordinal);
    private readonly Regex pattern;
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    public long Version { get; }
    public int Count { get; }

    public SkillDictionary(ClassifierCatalog catalog)
    {
        if (catalog is not { SchemaVersion: 1, Version: >= 0, Skills.Length: <= 10000 })
            throw new InvalidDataException("Invalid skill catalogue envelope.");

        var codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var skill in catalog.Skills)
        {
            if (skill is null || skill.Code is null || !Regex.IsMatch(skill.Code, "^[a-z][a-z0-9-]{0,63}$") ||
                !codes.Add(skill.Code) || !Term(skill.Name) || skill.Synonyms is not { Length: <= 50 } || !skill.Synonyms.All(Term))
                throw new InvalidDataException("Invalid skill catalogue entry.");

            foreach (var term in skill.Synonyms.Prepend(skill.Name).Append(skill.Code))
            {
                var normalized = Normalize(term);
                if (owners.TryGetValue(normalized, out var owner) && owner != skill.Code)
                    throw new InvalidDataException("Ambiguous skill catalogue alias.");
                owners[normalized] = skill.Code;
            }
        }

        var alternatives = string.Join('|', owners.Keys.OrderByDescending(term => term.Length)
            .ThenBy(term => term, StringComparer.Ordinal).Select(Regex.Escape));
        if (alternatives.Length > 2_000_000) throw new InvalidDataException("Skill matcher limit exceeded.");

        // Unicode identifier boundaries distinguish Java/JavaScript, Git/GitHub, C/C#/C++.
        // Longest aliases win at the same position, e.g. SQL Server before SQL.
        pattern = new Regex(owners.Count == 0 ? "(?!)" :
            @"(?<![\p{L}\p{N}_])(?<skill>" + alternatives + @")(?![\p{L}\p{N}_+#]|\.[\p{L}\p{N}_])",
            RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, TimeSpan.FromMilliseconds(200));
        Version = catalog.Version;
        Count = catalog.Skills.Length;
    }

    public static string Normalize(string value) => Spaces.Replace(value.Normalize(NormalizationForm.FormKC).Trim(), " ").ToUpperInvariant();
    private static bool Term(string? value) => value is { Length: > 0 and <= 255 } &&
        !string.IsNullOrWhiteSpace(value) && !value.Any(char.IsControl);

    public string? Resolve(string term) => owners.GetValueOrDefault(Normalize(term));

    // Positions refer to the normalized input, used only inside the parser, never as employer quotes.
    public SkillOccurrence[] Find(string normalized) => pattern.Matches(normalized)
        .Select(match => new SkillOccurrence(owners[match.Groups["skill"].Value], match.Index, match.Length)).ToArray();
}
