using System.Text.RegularExpressions;

namespace VacancyProcessingService.Domain.Classification;

// Only linguistic frames with no omitted skill slot. Unknown words and numeric
// technology qualifiers stay in the residue and block a complete classification.
internal static class RequirementLanguage
{
    private static readonly Regex Frames = new(@"\b(?:
        (?:ОПЫТ\s+РАБОТЫ\s+)?В\s+РОЛИ\s+(?:ТЕСТИРОВЩИКА|АНАЛИТИКА|РАЗРАБОТЧИКА)
        |НА\s+ПРОЕКТАХ
        |(?:УМЕНИЕ\s+)?ПРИМЕНЯТЬ\s+ИХ\s+НА\s+ПРАКТИКЕ
        |В\s+ТОМ\s+ЧИСЛЕ\s+УЧЕБНЫЙ
        |В\s+(?:ТЕЧЕНИЕ\s+)?(?:НЕ\s+МЕНЕЕ\s+)?ПОСЛЕДНИХ
        |ОТ\s+(\d+)\s+ДО\s+(\d+)\s+(?:ЛЕТ|ГОДА?)
        )\b", RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));

    public static string RemoveFrames(string normalized) => Frames.Replace(normalized, " ");
}
