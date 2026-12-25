using System.Text.Json;
using VacancyProcessingService.Domain.Classification;

// Offline diagnostics: no HTTP calls, database writes or vacancy text in console output.
internal static class CorpusReview
{
    public static async Task RunAsync(string[] args)
    {
        if (args.Length != 3)
            throw new ArgumentException("Usage: <catalog.json> <vacancies.jsonl> <results.jsonl>");

        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var catalog = JsonSerializer.Deserialize<ClassifierCatalog>(await File.ReadAllTextAsync(args[0]), json)!;
        var dictionary = new SkillDictionary(catalog);
        var counts = new Dictionary<string, (int Total, int Recognized)>();
        var issues = new Dictionary<string, int>();
        await using var output = new StreamWriter(args[2]);

        foreach (var line in File.ReadLines(args[1]))
        {
            var vacancy = JsonSerializer.Deserialize<ReviewVacancy>(line, json)!;
            var result = KeySkillClassifier.Classify(vacancy.KeySkills, dictionary);
            var count = counts.GetValueOrDefault(vacancy.Direction);
            counts[vacancy.Direction] = (count.Total + 1, count.Recognized + (result.StructureRecognized ? 1 : 0));
            foreach (var issue in result.Issues) issues[issue] = issues.GetValueOrDefault(issue) + 1;
            await output.WriteLineAsync(JsonSerializer.Serialize(new { vacancy.Id, vacancy.Direction, result }, json));
        }

        Console.WriteLine(JsonSerializer.Serialize(new
        {
            classifierVersion = KeySkillClassifier.Version, catalog.Version, skills = dictionary.Count,
            directions = counts.Select(pair => new { direction = pair.Key, total = pair.Value.Total, recognized = pair.Value.Recognized }),
            issues
        }, json));
    }

    private sealed record ReviewVacancy(string Id, string Direction, string? Description, string[]? KeySkills);
}
