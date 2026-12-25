using VacancyService.Application.Dto;
using VacancyService.Application.Interfaces;
using VacancyService.Domain.Models;

namespace VacancyService.Application.Services;

public sealed class VacancyManager(IVacancyIngestionRepository repository, IVacancySkillResolver skills)
{
    // Collector search directions are independent of HH professional role IDs.
    private static readonly Dictionary<string, string> Directions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["analyst"] = "analyst", ["Системный аналитик"] = "analyst",
        ["csharp"] = "csharp", ["C# разработчик"] = "csharp",
        ["qa"] = "qa", ["Тестировщик"] = "qa"
    };

    public static bool IsDirection(string? direction) => direction is "analyst" or "csharp" or "qa";

    public async Task ProcessVacancy(VacancyProcessedMessage message, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.Snapshot == Guid.Empty || message.CollectedAt <= DateTimeOffset.UnixEpoch ||
            message.Direction is null || !Directions.TryGetValue(message.Direction.Trim(), out var direction))
            throw new ArgumentException("Не указаны корректные Snapshot, CollectedAt и Direction.");

        if (message.Type == "snapshot-completed")
        {
            if (message.ExpectedVacancies is not (>= 0 and <= 10000))
                throw new ArgumentException("ExpectedVacancies должен быть в диапазоне 0–10000.");
        }
        else if (message.Type == "vacancy")
        {
            if (string.IsNullOrWhiteSpace(message.VacancyId) || message.VacancyId.Length > 255 ||
                string.IsNullOrWhiteSpace(message.Title) || message.Title.Length > 500 ||
                message.Level is not ("unspecified" or "intern" or "junior" or "middle" or "senior") ||
                message.Levels is not null && (message.Levels.Length > 4 ||
                    message.Levels.Any(level => level is not ("intern" or "junior" or "middle" or "senior")) ||
                    message.Levels.Distinct().Count() != message.Levels.Length) ||
                message.Region?.Length > 255 || message.Url?.Length > 2048 ||
                !Terms(message.Required) || !Terms(message.Desired) || !Terms(message.Mentioned) ||
                message.KeySkills is null || !Terms(message.KeySkills.ToArray()))
                throw new ArgumentException("Некорректные поля обработанной вакансии.");
        }
        else throw new ArgumentException("Неизвестный тип сообщения.");

        var resolved = message.Type == "vacancy"
            ? await skills.ResolveAsync(message, direction, cancellation) : new ResolvedVacancySkills([]);
        if (resolved.Classification is { } classification)
        {
            message.Required = classification.Required;
            message.Desired = []; message.Mentioned = [];
            message.StructureRecognized = classification.StructureRecognized;
            message.CatalogVersion = classification.CatalogVersion;
            message.ClassifierVersion = classification.ClassifierVersion;
            message.ClassificationIssues = classification.Issues;
            message.UnrecognizedTerms = classification.UnrecognizedTerms;
        }
        await repository.StoreAsync(message, direction, resolved.Skills, cancellation);
    }

    private static bool Terms(string[]? terms) => terms is { Length: <= 64 } &&
        terms.All(term => !string.IsNullOrWhiteSpace(term) && term.Length <= 255);
}
