using System.Text.Json;
using VacancyProcessingService.Domain.Classification;

internal static class GoldCases
{
    internal static void Verify(SkillDictionary dictionary, Action<bool, string> check)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "requirements.gold.json");
        var document = JsonSerializer.Deserialize<GoldDocument>(File.ReadAllText(path),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        foreach (var sample in document.Cases)
        {
            var actual = RequirementClassifier.Classify(sample.Description, [], dictionary);
            static bool Same(string[] expected, string[] received) => expected.Order(StringComparer.Ordinal)
                .SequenceEqual(received.Order(StringComparer.Ordinal));
            check(actual.StructureRecognized == sample.StructureRecognized &&
                Same(sample.Required, actual.Required) && Same(sample.Desired, actual.Desired) &&
                Same(sample.Mentioned, actual.Mentioned) && (sample.Issue is null || actual.Issues.Contains(sample.Issue)),
                "Labelled case " + sample.Id + " :: " + JsonSerializer.Serialize(actual));
        }
    }

    private sealed record GoldDocument(GoldCase[] Cases);
    private sealed record GoldCase(string Id, string Description, string[] Required, string[] Desired,
        string[] Mentioned, bool StructureRecognized, string? Issue);
}
