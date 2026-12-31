using System.Text.Json;
using System.Text.RegularExpressions;
using VacancyProcessingService.Application.Interfaces;
using VacancyProcessingService.Domain.Classification;

namespace VacancyProcessingService.Application.Services;

// Textual evidence is necessary, but not proof that the model understood the
// requirement. All accepted candidates still require a human pilot evaluation.
public static class AiSkillResponseValidator
{
    public static AiExtraction Parse(string json, string description, SkillDictionary dictionary)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 1 ||
                !root.TryGetProperty("skills", out var skills) || skills.ValueKind != JsonValueKind.Array || skills.GetArrayLength() > 40)
                return Invalid("invalid-schema");
            var output = new List<AiSkillCandidate>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in skills.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Count() != 3 ||
                    !Text(item, "name", 100, out var name) || !Text(item, "category", 20, out var category) ||
                    !Text(item, "evidence", 500, out var evidence) ||
                    category is not ("required" or "desired" or "mentioned" or "ambiguous")) return Invalid("invalid-skill");
                // Require a verbatim excerpt of the submitted description and
                // the literal skill spelling within it. No invented aliases.
                if (!description.Contains(evidence, StringComparison.Ordinal) || !Regex.IsMatch(evidence,
                        @"(?<![\p{L}\p{N}_])" + Regex.Escape(name) + @"(?![\p{L}\p{N}_+#]|\.[\p{L}\p{N}_])",
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)))
                    return Invalid("unsupported-evidence");
                var code = dictionary.Resolve(name);
                if (!seen.Add(code ?? SkillDictionary.Normalize(name))) return Invalid("duplicate-or-conflicting-skill");
                output.Add(new(name, category, evidence, code));
            }
            return new(output.Count == 0 ? "no-skills" : "candidates", output.ToArray());
        }
        catch (Exception failure) when (failure is JsonException or RegexMatchTimeoutException or ArgumentException)
        { return Invalid("invalid-json"); }
    }

    private static AiExtraction Invalid(string issue) => new("invalid-response", [], issue);
    private static bool Text(JsonElement item, string key, int max, out string value)
    {
        value = "";
        if (!item.TryGetProperty(key, out var property) || property.ValueKind != JsonValueKind.String) return false;
        value = property.GetString()!;
        return value.Length > 0 && value.Length <= max && !string.IsNullOrWhiteSpace(value) &&
            (key == "evidence" || !value.Any(char.IsControl)) && value == value.Trim();
    }
}
