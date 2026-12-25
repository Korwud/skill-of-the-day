using System.Text.RegularExpressions;

namespace VacancyProcessingService.Domain.Classification;

public sealed record RequirementClassification(bool StructureRecognized, string[] Required,
    string[] Desired, string[] Mentioned, string[] UnrecognizedTerms, string[] Issues);

// Deliberately conservative rules, not a general natural-language understanding model.
public static class RequirementClassifier
{
    public const string Version = "rules-v3";
    private enum Section { Unknown, Required, Desired, Other }
    private static Regex Rule(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));

    private static readonly (Section Section, string[] Names)[] Headings =
    [
        (Section.Required, [
            "ОБЯЗАТЕЛЬНЫЕ ТРЕБОВАНИЯ", "ТРЕБОВАНИЯ К КАНДИДАТУ", "ТРЕБОВАНИЯ К КАНДИДАТАМ", "ТРЕБОВАНИЯ",
            "ТРЕБУЕМЫЕ КОМПЕТЕНЦИИ", "НЕОБХОДИМЫЕ НАВЫКИ", "ПРОФЕССИОНАЛЬНЫЕ НАВЫКИ", "ЧТО НУЖНО ЗНАТЬ",
            "ЧТО НУЖНО ДЛЯ РАБОТЫ", "ЧТО МЫ ОЖИДАЕМ ОТ КАНДИДАТА", "ЧТО МЫ ОЖИДАЕМ", "МЫ ОЖИДАЕМ ОТ ВАС",
            "МЫ ОЖИДАЕМ ОТ КАНДИДАТА", "МЫ ОЖИДАЕМ, ЧТО ВЫ", "МЫ ОЖИДАЕМ", "ОЖИДАЕМ ОТ ВАС",
            "НАШИ ОЖИДАНИЯ ОТ КАНДИДАТОВ", "НАШИ ОЖИДАНИЯ ОТ КАНДИДАТА", "НАШИ ОЖИДАНИЯ", "ЧТО МЫ ЖДЕМ ОТ ТЕБЯ",
            "ЧТО МЫ ЖДЕМ ОТ ВАС", "ЧТО МЫ ЖДЕМ ОТ КАНДИДАТА", "МЫ ЖДЕМ ОТ ТЕБЯ", "МЫ ЖДЕМ ОТ ВАС", "ЖДЕМ ОТ ТЕБЯ",
            "ЖДЕМ ОТ ВАС", "ЧТО ЖДЕМ ОТ КАНДИДАТА", "ЧТО ДЛЯ НАС ВАЖНО", "ЧТО ВАЖНО ДЛЯ НАС", "ДЛЯ НАС ВАЖНО",
            "НАМ ВАЖНО", "ДЛЯ НАС ВАЖНО, ЧТОБЫ ВЫ", "ВАЖНО ДЛЯ НАС", "ЧТО НУЖНО УМЕТЬ", "ДЛЯ ЭТОГО НУЖНО",
            "МЫ ЖДЕМ, ЧТО ВЫ", "ВАШ ОПЫТ И НАВЫКИ", "ДЛЯ НАС ВАЖНЫ", "КАКИЕ ЗНАНИЯ И НАВЫКИ НАМ ВАЖНЫ",
            "REQUIRED SKILLS", "REQUIREMENTS", "MUST HAVE"
        ]),
        (Section.Desired, [
            "БУДЕТ ПРЕИМУЩЕСТВОМ", "ПРЕИМУЩЕСТВОМ БУДЕТ", "БУДЕТ БОЛЬШИМ ПЛЮСОМ", "БУДЕТ ПЛЮСОМ", "ПЛЮСОМ БУДЕТ",
            "ДОПОЛНИТЕЛЬНЫМ ПЛЮСОМ БУДЕТ", "ЖЕЛАТЕЛЬНЫЕ НАВЫКИ", "ДОПОЛНИТЕЛЬНЫЕ НАВЫКИ", "ЖЕЛАТЕЛЬНО",
            "ПРИВЕТСТВУЕТСЯ", "ПРИВЕТСТВУЮТСЯ", "НАШИ ПОЖЕЛАНИЯ К КАНДИДАТУ", "ПОЖЕЛАНИЯ К КАНДИДАТАМ",
            "NICE TO HAVE", "PREFERRED SKILLS", "PREFERRED", "BONUS"
        ]),
        (Section.Other, [
            "ОБЯЗАННОСТИ", "ЧЕМ ПРЕДСТОИТ ЗАНИМАТЬСЯ", "ЧЕМ ВАМ ПРЕДСТОИТ ЗАНИМАТЬСЯ", "ВАМ ПРЕДСТОИТ",
            "ЧТО ПРЕДСТОИТ ДЕЛАТЬ", "ЗАДАЧИ", "ВАШИ ЗАДАЧИ", "ЧТО МЫ ПРЕДЛАГАЕМ", "МЫ ПРЕДЛАГАЕМ", "ПРЕДЛАГАЕМ",
            "ОТ НАС", "УСЛОВИЯ", "УСЛОВИЯ РАБОТЫ", "УСЛОВИЯ И ПРЕИМУЩЕСТВА", "НАШ СТЕК", "СТЕК", "СТЕК ТЕХНОЛОГИЙ",
            "ТЕХНОЛОГИЧЕСКИЙ СТЕК", "О КОМПАНИИ", "ПОЧЕМУ ВЫБИРАЮТ НАС", "ПРЕИМУЩЕСТВА РАБОТЫ", "ЭТАПЫ ОТБОРА",
            "ПРОЦЕСС СОБЕСЕДОВАНИЯ", "RESPONSIBILITIES", "BENEFITS", "WE OFFER", "OUR STACK", "ABOUT US",
            "ВАС ЖДУТ ТАКИЕ ЗАДАЧИ", "ВЫ БУДЕТЕ", "ЧТО ПРЕДЛАГАЕМ", "ПРЕДЛАГАЕМ ВАМ", "ЭТАПЫ СОБЕСЕДОВАНИЙ",
            "КЛЮЧЕВЫЕ НАВЫКИ", "О НАС", "МЫ ДАЕМ", "МЫ ДАЕМ ВАМ", "ВАС ЖДУТ", "ПРИСОЕДИНЯЙСЯ К НАМ",
            "ПРИСОЕДИНЯЙТЕСЬ К НАМ"
        ])
    ];
    private static readonly (Section Section, string Name)[] OrderedHeadings = Headings
        .SelectMany(item => item.Names.Select(name => (item.Section, Name: name)))
        .OrderByDescending(item => item.Name.Length).ToArray();
    private static readonly Regex RequirementIntroduction = Rule(@"^(?:МЫ ОЖИДАЕМ, ЧТО С (?:НАШИМИ )?ЗАДАЧАМИ (?:ЛУЧШЕ ВСЕГО )?СПРАВ(?:ИТСЯ|ЯТСЯ) КАНДИДАТ(?:Ы)?(?:, ИМЕЮЩИЕ ОПЫТ| С ОПЫТОМ)|ЧЕГО МЫ ЖДЕМ ОТ СПЕЦИАЛИСТА|ЧТОБЫ СПРАВЛЯТЬСЯ С ЗАДАЧАМИ НЕОБХОДИМО|НАШИ ПОЖЕЛАНИЯ К ЗНАНИЯМ И ОПЫТУ)[:?]$");
    private static readonly Regex UnknownRequirementHeading = Rule(@"\b(?:ТРЕБОВАНИЯ|ОЖИДАЕМ|ОЖИДАНИЯ|ЖДЕМ|КОМПЕТЕНЦИИ|НАВЫКИ|ПОЖЕЛАНИЯ|НЕОБХОДИМО)\b");
    private static readonly Regex Sentences = Rule(@";\s*|(?<=[.!?])\s+|,\s*(?=(?:ЖЕЛАТЕЛЬНО|ОБЯЗАТЕЛЬНО|БУДЕТ ПЛЮСОМ|NICE TO HAVE|MUST HAVE)\b)");
    private static readonly Regex Bullet = Rule(@"^\s*(?:[-*•–—]+|\d+[.)])\s*");
    private static readonly Regex Optional = Rule(@"\b(?:ЖЕЛАТЕЛ\p{L}*|БУДЕТ (?:БОЛЬШИМ )?ПЛЮСОМ|БУДЕТ ПРЕИМУЩЕСТВОМ|(?:ПЛЮСОМ|ПРЕИМУЩЕСТВОМ) БУДЕТ|ПРИВЕТСТВУЕТСЯ|ПРИВЕТСТВУЮТСЯ|NICE TO HAVE|PREFER(?:RED|ABLE)?|OPTIONAL|A PLUS)\b");
    private static readonly Regex Mandatory = Rule(@"\b(?:ОБЯЗАТЕЛ(?:ЕН|ЬНА|ЬНО|ЬНЫ|ЬНЫЙ|ЬНОЕ|ЬНЫЕ|ЬНОГО|ЬНЫХ|ЬНЫМ|ЬНЫМИ|ЬНОЙ|ЬНУЮ)|ТРЕБУЕТСЯ|ТРЕБУЮТСЯ|НЕОБХОДИМ(?:О|А|Ы|ЫЙ|АЯ|ОЕ|ЫЕ|ОГО|ЫХ|УЮ)?|MUST HAVE|REQUIRED)\b");
    private static readonly Regex Negative = Rule(@"\b(?:НЕОБЯЗАТЕЛ\p{L}*|НЕ (?:ОБЯЗАТЕЛ\p{L}*|ТРЕБУ\p{L}*|НУЖ\p{L}*)|NOT REQUIRED|NOT MANDATORY|DO NOT REQUIRE)\b");
    private static readonly Regex Alternatives = Rule(@"\b(?:ИЛИ|ЛИБО|OR|EITHER)\b|/");
    private static readonly Regex UnhandledNegation = Rule(@"\b(?:НЕ|БЕЗ|NOT|WITHOUT)\b");
    private static readonly Regex Duration = Rule(@"\b(?:ОТ |БОЛЕЕ |НЕ МЕНЕЕ )?\d+(?:\s*[-–]\s*\d+)?(?:-Х)?\+?\s*(?:ЛЕТ|ГОДА?|YEARS?)\b");
    private static readonly Regex KnowledgeStart = Rule(@"^(?:ЗНАНИ\p{L}*|ПОНИМАНИ\p{L}*|ОПЫТ|УМЕНИ\p{L}*|ВЛАДЕНИ\p{L}*|РАЗРАБОТКА|УЧАСТИЕ|РАБОТА|УДАЛЕННАЯ|ГИБКИЙ|ГРАФИК|ОФИЦИАЛЬНОЕ|ПОЛНАЯ|KNOWLEDGE|EXPERIENCE)\b");
    private const string TestingAdjective = "(?:ФУНКЦИОНАЛЬНОГО|ИНТЕГРАЦИОННОГО|РЕГРЕССИОННОГО|РУЧНОГО|АВТОМАТИЗИРОВАННОГО)";
    private static readonly Regex CoordinatedTesting = Rule(@"\b(?<prefix>(?:" + TestingAdjective + @"\s*(?:,\s*(?:И\s+)?|И\s+))+)(?<last>" + TestingAdjective + @")\s+ТЕСТИРОВАНИЯ\b");
    private static readonly Regex TestingModifier = Rule(TestingAdjective);
    private static readonly Regex CoordinatedMobileTesting = Rule(@"\bТЕСТИРОВАНИЯ UI И МОБИЛЬНЫХ ПРИЛОЖЕНИЙ\b");
    private static readonly HashSet<string> GeneralQualities = new([
        "teamwork", "communication", "analytical-thinking", "attention-to-detail",
        "independence", "learnability", "responsibility"
    ], StringComparer.Ordinal);
    private static readonly Regex Abbreviations = Rule(@"\bТ\.\s*(?:Д|П|Е)\.");
    private static readonly Regex Words = Rule(@"[\p{L}\p{N}][\p{L}\p{N}_+#.]*");
    private static readonly HashSet<string> Grammar = new((
        "ЗНАНИЕ ЗНАНИЯ ЗНАНИЙ ЗНАНИЕМ ЗНАТЬ ОПЫТ ОПЫТОМ ОПЫТА РАБОТЫ РАБОТА РАБОТАТЬ РАБОТАТЬСЯ " +
        "ВЛАДЕНИЕ ВЛАДЕТЬ ВЛАДЕНИЯ УМЕНИЕ УМЕТЬ НАВЫКИ НАВЫК НАВЫКАМИ НАВЫКОВ ИСПОЛЬЗОВАНИЯ ИСПОЛЬЗОВАТЬ " +
        "ПРАКТИЧЕСКИЙ ПРАКТИЧЕСКОЕ ПРАКТИЧЕСКИЕ ПРАКТИЧЕСКОГО УВЕРЕННЫЙ УВЕРЕННОЕ УВЕРЕННО УВЕРЕННОГО " +
        "ХОРОШИЙ ХОРОШЕЕ ХОРОШЕГО ОТЛИЧНОЕ БАЗОВЫЙ БАЗОВОЕ БАЗОВЫЕ БАЗОВЫХ ГЛУБОКОЕ " +
        "ПОНИМАНИЕ ПОНИМАТЬ ПОНИМАНИЯ ПРИНЦИПОВ ОСНОВ ОСНОВНЫХ ГЛУБОКИЕ ГЛУБОКИХ ХОРОШИЕ ОТЛИЧНЫЕ УВЕРЕННЫЕ УВЕРЕННОМ " +
        "УРОВЕНЬ УРОВНЯ УРОВНЕ РАЗРАБОТКИ РАЗРАБОТКУ РАЗРАБАТЫВАТЬ ПРИЛОЖЕНИЙ ПРИЛОЖЕНИЯ ПЛАТФОРМЫ ПЛАТФОРМОЙ ЯЗЫКА ЯЗЫКЕ ПРОГРАММИРОВАНИЯ " +
        "ИСПОЛЬЗОВАНИЕМ ИСПОЛЬЗОВАНИЕ ИСПОЛЬЗОВАНИИ ПРИМЕНЕНИЯ ПРИМЕНЯТЬ РЕАЛЬНЫЙ КОММЕРЧЕСКИЙ КОММЕРЧЕСКОЙ КОММЕРЧЕСКОГО " +
        "ЗАПРОСЫ ЗАПРОСОВ ЗАПРОСАМИ ПРОСТЫЕ ПРОСТЫХ СЛОЖНЫЕ СЛОЖНЫХ ПИСАТЬ НАПИСАНИЯ СОСТАВЛЕНИЯ " +
        "СОСТАВЛЯТЬ БАЗОВОМ СФЕРЕ СРЕДСТВАМИ НОТАЦИЙ ПРОЕКТИРОВАНИЯ СПЕЦИФИКАЦИИ ТЕСТИРОВАТЬ ИХ " +
        "МИНИМАЛЬНЫЙ ОБЩИХ УВЕРЕННАЯ ХОРОШИХ БАЗОВОЙ СОВРЕМЕННЫХ ПРАКТИК ТЕХНИК НАЛИЧИЕ ЗНАНИЯМИ ЗНАНИЯХ МЕТОДОВ МЕТОДИК НАВЫКА " +
        "ПРИМЕНЯТЬ ПРАКТИКЕ ПОЛЬЗОВАТЬСЯ ОБЛАСТИ ПРОГРАММНОГО ОБЕСПЕЧЕНИЯ ОПИСАТЬ РАЗРАБАТЫВАТЬ УМЕЕТЕ " +
        "ПИСЬМЕННОЙ УСТНОЙ ПОЛЬЗОВАНИЯ ПОСТРОЕНИЯ НОТАЦИИ НОВЫХ СУЩЕСТВУЮЩИХ ОПИСАНИЕ ПРОСТОМ СЛОЖНОМ СОПРОВОЖДЕНИЮ " +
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
            if (required.Count > 0 && required.All(GeneralQualities.Contains))
                issues.Add("no-explicit-professional-skills");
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
                line = CoordinatedTesting.Replace(line, match =>
                    TestingModifier.Replace(match.Groups["prefix"].Value, "$0 ТЕСТИРОВАНИЯ") +
                    match.Groups["last"].Value + " ТЕСТИРОВАНИЯ");
                line = CoordinatedMobileTesting.Replace(line, "ТЕСТИРОВАНИЯ UI И ТЕСТИРОВАНИЯ МОБИЛЬНЫХ ПРИЛОЖЕНИЙ");
                line = Abbreviations.Replace(line, " ");
                if (RequirementIntroduction.IsMatch(line.Replace('Ё', 'Е'))) { section = Section.Required; continue; }
                if (!ReadHeading(ref line, ref section) && line.EndsWith(':') && dictionary.Resolve(line.TrimEnd(':')) is null)
                {
                    // An unsupported heading must not leak the preceding mandatory scope.
                    if (section == Section.Required || UnknownRequirementHeading.IsMatch(line.Replace('Ё', 'Е'))) issues.Add("unrecognized-heading");
                    section = Section.Unknown;
                    continue;
                }
                var lineSection = section;
                foreach (var part in Sentences.Split(line).Where(value => !string.IsNullOrWhiteSpace(value)))
                {
                    var sentence = part.Trim();
                    // An explicit section heading also applies to following lines;
                    // a sentence-level optional cue applies only to its own line.
                    if (ReadHeading(ref sentence, ref lineSection)) section = lineSection;
                    if (sentence.Length == 0) continue;
                    var occurrences = dictionary.Find(sentence);
                    var codes = occurrences.Select(item => item.Code).Distinct().ToArray();
                    // These exact clauses describe education, tenure or working conditions,
                    // not learnable skills. Never discard a clause that names a known skill.
                    if (codes.Length == 0 && NonSkillRequirement.IsMatch(sentence)) continue;
                    var isNegative = Negative.IsMatch(sentence);
                    var optional = Optional.Match(sentence);
                    var mandatory = Mandatory.IsMatch(Negative.Replace(sentence, " "));
                    // A leading optional cue scopes the rest of this line, not the next bullet.
                    if (optional.Success && optional.Index == 0 && !mandatory && !isNegative)
                        lineSection = Section.Desired;
                    if ((optional.Success && mandatory) || (isNegative && (mandatory || optional.Success)))
                        issues.Add("mixed-requirement-cues");
                    if (isNegative && codes.Length > 1) issues.Add("ambiguous-negation");
                    if (lineSection == Section.Required && optional.Success && optional.Index > 0 && codes.Length > 1)
                        issues.Add("ambiguous-optional-scope");
                    var kind = isNegative ? Section.Other : optional.Success ? Section.Desired :
                        mandatory ? Section.Required : lineSection;
                    if (isNegative) negative.UnionWith(codes);
                    (kind == Section.Required ? required : kind == Section.Desired ? desired : mentioned).UnionWith(codes);

                    if (kind != Section.Required && !isNegative) continue;
                    var residual = sentence.ToCharArray();
                    foreach (var occurrence in occurrences) Array.Fill(residual, ' ', occurrence.Index, occurrence.Length);
                    var remainder = new string(residual);
                    if (Alternatives.IsMatch(remainder)) issues.Add("alternative-requirements");
                    remainder = RequirementLanguage.RemoveFrames(remainder);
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

    private static bool ReadHeading(ref string line, ref Section section)
    {
        // Fold ё only in heading phrases. Skill aliases keep the same normalization
        // contract as SkillService, which owns validation of catalogue collisions.
        var heading = line.Replace('Ё', 'Е');
        foreach (var (kind, name) in OrderedHeadings)
        {
            if (heading.TrimEnd(':', '.', '?', '!', ' ') == name) { section = kind; line = ""; return true; }
            if (!heading.StartsWith(name, StringComparison.Ordinal)) continue;
            var suffix = line[name.Length..].TrimStart();
            if (suffix.Length == 0) continue;
            var separated = suffix[0] is ':' or '—' or '–' or '-';
            if (!separated && (kind == Section.Desired || line.Length <= name.Length || line[name.Length] != ' ' || !KnowledgeStart.IsMatch(suffix.Replace('Ё', 'Е')))) continue;
            section = kind;
            line = (separated ? suffix[1..] : suffix).TrimStart();
            return true;
        }
        return false;
    }
}
