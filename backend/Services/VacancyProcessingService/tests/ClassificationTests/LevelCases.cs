using System.Text.Json;
using VacancyLevels;
using VacancyProcessingService.Application.Services;
using VacancyProcessingService.Domain.Messages;

internal static class LevelCases
{
    public static void Verify(Action<bool, string> check)
    {
        foreach (var (title, expected) in new (string?, string)[]
        {
            ("Junior QA Engineer", "junior"), ("C# разработчик (Junior)", "junior"),
            ("Junior/Junior+ QA-инженер", "junior"), ("Junior / Младший аналитик", "junior"),
            ("Младшая разработчица", "junior"), ("Jr. .NET developer", "junior"),
            ("Ｍｉｄｄｌｅ .NET developer", "middle"), ("Middle+ QA Engineer", "middle"),
            ("Мидл системный аналитик", "middle"), ("Миддл разработчик", "middle"),
            ("Senior C# developer", "senior"), ("Старший аналитик (Senior)", "senior"),
            ("Сеньор / Синьор разработчик", "senior"), ("Sr. QA Engineer", "senior"),
            ("Стажёр-тестировщик", "intern"), ("Стажер .NET", "intern"),
            ("IT internship", "intern"), ("Trainee QA", "intern"),
            ("Middle / Senior .NET", "unspecified"), ("Junior-Middle QA", "unspecified"),
            ("Стажёр / Junior разработчик", "unspecified"), ("Не Junior", "unspecified"),
            ("non-junior developer", "unspecified"), ("pre-junior developer", "unspecified"),
            ("Internal tooling developer", "unspecified"), ("Seniority analyst", "unspecified"),
            ("Junior2 developer", "unspecified"), ("Team Lead .NET", "unspecified"),
            ("Ведущий системный аналитик", "unspecified"), ("Без опыта / от 1 до 3 лет", "unspecified"),
            ("SRE engineer", "unspecified"), (null, "unspecified"), ("  ", "unspecified"),
            (new string('x', 501), "unspecified")
        })
            check(TitleLevelClassifier.Classify(title).Level == expected, $"Title grade {title?[..Math.Min(title.Length, 60)] ?? "<null>"} -> {expected}");

        check(TitleLevelClassifier.Classify("Middle/Senior").Issue == "ambiguous-title-grade", "Conflicting explicit grades record an ambiguity");
        var processor = new VacancyProcessor();
        foreach (var experience in new[] { "noExperience", "between1And3", "between3And6", "moreThan6" })
        {
            foreach (var title in new[] { "Junior аналитик", "Аналитик" })
            {
                var result = processor.Process(new VacancyRawMessage
                {
                    Snapshot = Guid.NewGuid(), Direction = "analyst", CollectedAt = DateTime.UtcNow,
                    VacancyJson = JsonSerializer.Serialize(new { id = "grade-test", name = title, experience = new { id = experience, name = "Стаж" } }),
                    DetailsJson = """{"description":"Требуется Senior c опытом 10 лет","key_skills":[{"name":"SQL"}]}"""
                });
                check(result.Level == (title.StartsWith("Junior") ? "junior" : "unspecified") &&
                    result.LevelClassifierVersion == TitleLevelClassifier.Version && result.ExperienceId == experience && result.Experience == "Стаж",
                    $"Processor keeps experience {experience} separate from grade and ignores grades in descriptions");
            }
        }
    }
}
