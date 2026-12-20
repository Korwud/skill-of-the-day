using System.Text.RegularExpressions;

namespace VacancyProcessingService.Domain.Classification;

public sealed record RequirementClassification(bool StructureRecognized, string[] Required,
    string[] Desired, string[] Mentioned, string[] UnrecognizedTerms, string[] Issues);

// Deliberately conservative rules, not a general natural-language understanding model.
public static class RequirementClassifier
{
    public const string Version = "rules-v1";
    private enum Section { Unknown, Required, Desired, Other }
    private static Regex Rule(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));

    private static readonly (Section Section, string[] Names)[] Headings =
    [
        (Section.Required, ["ОБЯЗАТЕЛЬНЫЕ ТРЕБОВАНИЯ", "ТРЕБОВАНИЯ К КАНДИДАТУ", "ТРЕБОВАНИЯ", "ЧТО МЫ ОЖИДАЕМ", "МЫ ОЖИДАЕМ ОТ ВАС", "ЧТО НУЖНО ЗНАТЬ", "REQUIRED SKILLS", "REQUIREMENTS", "MUST HAVE"]),
        (Section.Desired, ["БУДЕТ ПРЕИМУЩЕСТВОМ", "БУДЕТ ПЛЮСОМ", "ЖЕЛАТЕЛЬНЫЕ НАВЫКИ", "ДОПОЛНИТЕЛЬНЫЕ НАВЫКИ", "ЖЕЛАТЕЛЬНО", "NICE TO HAVE", "PREFERRED SKILLS", "PREFERRED", "BONUS"]),
        (Section.Other, ["ОБЯЗАННОСТИ", "ЧЕМ ПРЕДСТОИТ ЗАНИМАТЬСЯ", "ЗАДАЧИ", "ЧТО МЫ ПРЕДЛАГАЕМ", "МЫ ПРЕДЛАГАЕМ", "УСЛОВИЯ", "НАШ СТЕК", "О КОМПАНИИ", "RESPONSIBILITIES", "BENEFITS", "WE OFFER", "OUR STACK", "ABOUT US"])
    ];
    private static readonly Regex Sentences = Rule(@";\s*|(?<=[.!?])\s+|,\s*(?=(?:ЖЕЛАТЕЛЬНО|ОБЯЗАТЕЛЬНО|БУДЕТ ПЛЮСОМ|NICE TO HAVE|MUST HAVE)\b)");
    private static readonly Regex Bullet = Rule(@"^\s*(?:[-*•–—]+|\d+[.)])\s*");
    private static readonly Regex Optional = Rule(@"\b(?:ЖЕЛАТЕЛ\p{L}*|БУДЕТ ПЛЮСОМ|БУДЕТ ПРЕИМУЩЕСТВОМ|NICE TO HAVE|PREFER(?:RED|ABLE)?|OPTIONAL|A PLUS)\b");
    private static readonly Regex Mandatory = Rule(@"\b(?:ОБЯЗАТЕЛ\p{L}*|ТРЕБУЕТСЯ|ТРЕБУЮТСЯ|НЕОБХОДИМ\p{L}*|MUST HAVE|REQUIRED)\b");
    private static readonly Regex Negative = Rule(@"\b(?:НЕОБЯЗАТЕЛ\p{L}*|НЕ (?:ОБЯЗАТЕЛ\p{L}*|ТРЕБУ\p{L}*|НУЖ\p{L}*)|NOT REQUIRED|NOT MANDATORY|DO NOT REQUIRE)\b");
    private static readonly Regex Alternatives = Rule(@"\b(?:ИЛИ|ЛИБО|OR|EITHER)\b|/");
    private static readonly Regex UnhandledNegation = Rule(@"\b(?:НЕ|БЕЗ|NOT|WITHOUT)\b");
    private static readonly Regex Duration = Rule(@"\b(?:ОТ |БОЛЕЕ |НЕ МЕНЕЕ )?\d+\+?\s*(?:ЛЕТ|ГОДА?|YEARS?)\b");
    private static readonly Regex Words = Rule(@"[\p{L}\p{N}][\p{L}\p{N}_+#.]*");
    private static readonly HashSet<string> Grammar = new((
        "ЗНАНИЕ ЗНАНИЯ ЗНАНИЙ ЗНАНИЕМ ЗНАТЬ ОПЫТ ОПЫТОМ ОПЫТА РАБОТЫ РАБОТА РАБОТАТЬ РАБОТАТЬСЯ " +
        "ВЛАДЕНИЕ ВЛАДЕТЬ ВЛАДЕНИЯ УМЕНИЕ УМЕТЬ НАВЫКИ НАВЫК НАВЫКАМИ НАВЫКОВ ИСПОЛЬЗОВАНИЯ ИСПОЛЬЗОВАТЬ " +
        "ПРАКТИЧЕСКИЙ ПРАКТИЧЕСКОЕ ПРАКТИЧЕСКИЕ ПРАКТИЧЕСКОГО УВЕРЕННЫЙ УВЕРЕННОЕ УВЕРЕННО УВЕРЕННОГО " +
        "ХОРОШИЙ ХОРОШЕЕ ХОРОШЕГО ОТЛИЧНОЕ БАЗОВЫЙ БАЗОВОЕ БАЗОВЫЕ БАЗОВЫХ ГЛУБОКОЕ " +
        "И А ТАКЖЕ С СО В ВО НА ПО ДЛЯ ОТ ДО К КАК ЕСТЬ ВАС ВЫ ИМЕЕТЕ " +
        "KNOWLEDGE EXPERIENCE EXPERIENCED WITH IN OF AND ALSO STRONG GOOD BASIC PRACTICAL PROFICIENCY UNDERSTANDING KNOW SKILLS SKILL HAVE YOU").Split(' '), StringComparer.Ordinal);

    public static RequirementClassification Classify(string? description, IEnumerable<string> keySkills, SkillDictionary dictionary)
    {
        var required = new HashSet<string>(StringComparer.Ordinal);
        var desired = new HashSet<string>(StringComparer.Ordinal);
        var mentioned = new HashSet<string>(StringComparer.Ordinal);
        var negative = new HashSet<string>(StringComparer.Ordinal);
        var unknown = new HashSet<string>(StringComparer.Ordinal);
        var issues = new HashSet<string>(StringComparer.Ordinal);
        var section = Section.Unknown;

        RequirementClassification Result()
        {
            if (required.Overlaps(negative)) issues.Add("conflicting-requirements");
            if (required.Count == 0) issues.Add("no-explicit-required-skills");
            if (required.Count > 64 || desired.Count > 64 || mentioned.Count > 64) issues.Add("too-many-skills");
            string[] Sorted(IEnumerable<string> values) => values.Order(StringComparer.Ordinal).Take(64).ToArray();
            return new(issues.Count == 0, Sorted(required), Sorted(desired.Except(required)),
                Sorted(mentioned.Except(required).Except(desired)), Sorted(unknown), issues.Order(StringComparer.Ordinal).ToArray());
        }

        try
        {
            foreach (var term in keySkills.Take(65))
            {
                if (string.IsNullOrWhiteSpace(term) || term.Length > 255) { issues.Add("invalid-key-skill"); continue; }
                if (dictionary.Resolve(term) is { } code) mentioned.Add(code);
                else unknown.Add(term.Trim());
            }
            if (dictionary.Count == 0) issues.Add("empty-catalogue");
            if (description is not { Length: > 0 }) { issues.Add("missing-description"); return Result(); }
            if (description.Length > 128000) { issues.Add("description-too-large"); return Result(); }

            foreach (var rawLine in description.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var line = Bullet.Replace(SkillDictionary.Normalize(rawLine), "");
                if (line.Length > 4000) { issues.Add("line-too-large"); continue; }
                ReadHeading(ref line, ref section);
                foreach (var part in Sentences.Split(line).Where(value => !string.IsNullOrWhiteSpace(value)))
                {
                    var sentence = part.Trim();
                    ReadHeading(ref sentence, ref section);
                    if (sentence.Length == 0) continue;
                    var occurrences = dictionary.Find(sentence);
                    var codes = occurrences.Select(item => item.Code).Distinct().ToArray();
                    var isNegative = Negative.IsMatch(sentence);
                    var optional = Optional.Match(sentence);
                    var mandatory = Mandatory.IsMatch(Negative.Replace(sentence, " "));
                    if ((optional.Success && mandatory) || (isNegative && (mandatory || optional.Success)))
                        issues.Add("mixed-requirement-cues");
                    if (isNegative && codes.Length > 1) issues.Add("ambiguous-negation");
                    if (section == Section.Required && optional.Success && optional.Index > 0 && codes.Length > 1)
                        issues.Add("ambiguous-optional-scope");
                    var kind = isNegative ? Section.Other : optional.Success ? Section.Desired :
                        mandatory ? Section.Required : section;
                    if (isNegative) negative.UnionWith(codes);
                    (kind == Section.Required ? required : kind == Section.Desired ? desired : mentioned).UnionWith(codes);

                    if (kind != Section.Required && !isNegative) continue;
                    var residual = sentence.ToCharArray();
                    foreach (var occurrence in occurrences) Array.Fill(residual, ' ', occurrence.Index, occurrence.Length);
                    var remainder = new string(residual);
                    if (Alternatives.IsMatch(remainder)) issues.Add("alternative-requirements");
                    remainder = Negative.Replace(remainder, " ");
                    remainder = Duration.Replace(remainder, " ");
                    if (UnhandledNegation.IsMatch(remainder)) issues.Add("ambiguous-negation");
                    remainder = Mandatory.Replace(Optional.Replace(remainder, " "), " ");
                    var unexplained = Words.Matches(remainder).Select(match => match.Value.TrimEnd('.'))
                        .Where(word => !Grammar.Contains(word)).ToArray();
                    if (unexplained.Length > 0)
                    {
                        issues.Add(isNegative ? "ambiguous-negation" : "unresolved-required-text");
                        foreach (var word in unexplained.Where(word => word.Length <= 255)) unknown.Add(word);
                    }
                }
            }
        }
        catch (RegexMatchTimeoutException) { issues.Add("matcher-timeout"); }
        return Result();
    }

    private static void ReadHeading(ref string line, ref Section section)
    {
        foreach (var (kind, names) in Headings)
        foreach (var name in names)
        {
            if (line.TrimEnd(':', '.', ' ') == name) { section = kind; line = ""; return; }
            if (!line.StartsWith(name, StringComparison.Ordinal)) continue;
            var suffix = line[name.Length..].TrimStart();
            if (suffix.Length == 0 || suffix[0] is not (':' or '—' or '–')) continue;
            section = kind;
            line = suffix[1..].TrimStart();
            return;
        }
    }
}
