using VacancyLevels;

internal static class DirectionCases
{
    public static void Verify(Action<bool, string> check)
    {
        foreach (var (direction, title, roles, skills, expected) in new (string, string, string[], string[], bool)[]
        {
            ("qa", "Тестировщик", ["124"], ["SQL"], true),
            ("Тестировщик", "QA automation engineer", ["96"], ["Python"], true),
            ("qa", "Контролёр ОТК / тестировщик продукции", ["149"], ["SQL"], false),
            ("qa", "Инженер по качеству", ["44"], ["Git", "SQL"], false),
            ("qa", "Менеджер по качеству", ["183"], ["Тестирование"], false),
            ("qa", "Тестировщик матрасов", [], ["SQL"], false),
            ("qa", "Тестировщик ПО", [], ["SQL"], true),
            ("qa", "QA Engineer", ["149"], ["SQL"], false),
            ("qa", "QA Engineer", ["124", "149"], ["SQL"], true),
            ("qa", "Инженер по тестированию клиентских приложений", ["40"], ["Postman"], true),
            ("qa", "QA engineer", ["40"], ["SQL"], true),
            ("analyst", "Системный аналитик", ["148"], [], true),
            ("Системный аналитик", "Бизнес / системный аналитик", ["150"], [], true),
            ("analyst", "Финансовый аналитик", ["10"], ["SQL"], false),
            ("analyst", "Системный аналитик", ["10"], ["SQL"], false),
            ("analyst", "Системный аналитик 1С", ["10"], ["1С: Предприятие 8"], true),
            ("analyst", "Аналитик сектора системного анализа и проектирования", ["10"], ["Системный анализ"], true),
            ("analyst", "Аналитик (Системный/DWH/ETL)", ["156"], ["DWH"], true),
            ("analyst", "Системный аналитик", ["40"], ["UML"], true),
            ("analyst", "Системный аналитик", [], [], true),
            ("analyst", "Analyst", [], ["SQL"], false),
            ("csharp", "C# разработчик", ["96"], [], true),
            ("C# разработчик", ".NET разработчик", ["96"], [], true),
            ("csharp", "Разработчик", ["96"], ["C#"], true),
            ("csharp", "C++ разработчик", ["96"], ["C++"], false),
            ("csharp", "C# разработчик", ["40"], ["C#"], true),
            ("csharp", "С# разработчик", ["96"], [], true),
            ("csharp", "Java разработчик", ["96"], ["Java"], false),
            ("csharp", "Dotnet developer", [], [], true),
            ("bad", "QA Engineer", ["124"], [], false)
        })
            check(DirectionClassifier.Classify(direction, title, roles, skills).Relevant == expected,
                $"Professional relevance {direction}/{title} -> {expected}");
    }
}
