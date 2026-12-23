namespace VacancyProcessingService.Domain.Classification;

// HH supplies a list of key skills without mandatory/optional categories.
// Required is the existing wire field for the set used to calculate coverage;
// here it means all listed key skills, not all requirements in the description.
public static class KeySkillClassifier
{
    public const string Version = "hh-key-skills-v1";

    public static RequirementClassification Classify(IEnumerable<string>? keySkills, SkillDictionary dictionary)
    {
        var skills = new HashSet<string>(StringComparer.Ordinal);
        var unknown = new HashSet<string>(StringComparer.Ordinal);
        var issues = new HashSet<string>(StringComparer.Ordinal);
        var terms = (keySkills ?? []).Take(65).ToArray();
        if (dictionary.Count == 0) issues.Add("empty-catalogue");
        if (terms.Length == 0) issues.Add("no-key-skills");
        if (terms.Length > 64) issues.Add("too-many-key-skills");
        foreach (var term in terms.Take(64))
        {
            if (string.IsNullOrWhiteSpace(term) || term.Length > 255 || term.Any(char.IsControl))
            {
                issues.Add("invalid-key-skill");
                continue;
            }
            if (dictionary.Resolve(term) is { } code) skills.Add(code);
            else unknown.Add(term.Trim());
        }
        // Dropping an unknown tag would undercount the deficit and overstate coverage.
        // Keep it in the accumulator and exclude this vacancy until the catalogue resolves it.
        if (unknown.Count > 0) issues.Add("unresolved-key-skills");
        return new(issues.Count == 0, skills.Order(StringComparer.Ordinal).ToArray(), [], [],
            unknown.Order(StringComparer.Ordinal).ToArray(), issues.Order(StringComparer.Ordinal).ToArray());
    }
}
