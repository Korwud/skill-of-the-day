using System.Text.RegularExpressions;

namespace VacancyProcessingService.Domain.Classification;

// Whole-clause allowlist. It must not swallow a technology, language or specialty
// after an education/experience prefix: those still require dictionary resolution.
internal static class NonSkillRequirement
{
    private static readonly Regex Pattern = new(@"^(?:
        (?:ВЫСШЕЕ|НЕОКОНЧЕННОЕ\s+ВЫСШЕЕ|СРЕДНЕЕ\s+СПЕЦИАЛЬНОЕ)
            (?:\s*\(НЕОКОНЧЕННОЕ\))?(?:\s+(?:ТЕХНИЧЕСКОЕ|ПРОФИЛЬНОЕ))?\s+ОБРАЗОВАНИЕ
        |ОПЫТ\s+РАБОТЫ(?:\s+(?:НА\s+(?:АНАЛОГИЧНОЙ|СХОДНОЙ)\s+(?:ПОЗИЦИИ|ДОЛЖНОСТИ)
            |(?:СИСТЕМНЫМ\s+)?АНАЛИТИКОМ|ТЕСТИРОВЩИКОМ|РАЗРАБОТЧИКОМ))?
            \s+(?:(?:ОТ|БОЛЕЕ|НЕ\s+МЕНЕЕ)\s+)?\d+(?:-Х)?\+?\s+(?:ЛЕТ|ГОДА?)
        |(?:РАБОТА\s+)?(?:ТОЛЬКО\s+)?В\s+ОФИСЕ
        |(?:УДАЛЕНН(?:АЯ|ЫЙ)\s+(?:РАБОТА|ФОРМАТ)|ПОЛН(?:АЯ\s+ЗАНЯТОСТЬ|ЫЙ\s+РАБОЧИЙ\s+ДЕНЬ))
        )\s*[.;!]?$", RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));

    public static bool IsMatch(string normalized) => Pattern.IsMatch(normalized.Replace('Ё', 'Е'));
}
