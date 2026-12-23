using VacancyProcessingService.Application.Interfaces;
using VacancyProcessingService.Domain.Classification;
using VacancyProcessingService.Domain.Messages;

namespace VacancyProcessingService.Application.Services;

public sealed class VacancyClassification(ISkillCatalogSource catalogs)
{
    public async Task ApplyAsync(VacancyProcessedMessage message, CancellationToken cancellation)
    {
        if (message.Type != "vacancy") return;
        var dictionary = await catalogs.GetAsync(cancellation);
        cancellation.ThrowIfCancellationRequested();
        // The description (including HTML parsing failures) is not evidence for this calculation.
        var result = KeySkillClassifier.Classify(message.KeySkills, dictionary);
        message.Required = result.Required;
        message.Desired = result.Desired;
        message.Mentioned = result.Mentioned;
        message.StructureRecognized = result.StructureRecognized;
        message.CatalogVersion = dictionary.Version;
        message.ClassifierVersion = KeySkillClassifier.Version;
        message.ClassificationIssues = result.Issues;
        message.UnrecognizedTerms = result.UnrecognizedTerms;
    }
}
