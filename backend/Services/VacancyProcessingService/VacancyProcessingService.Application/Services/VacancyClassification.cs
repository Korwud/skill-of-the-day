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
        // Only parser failures survive reclassification; imported aliases can resolve older issues.
        var priorIssues = message.ClassificationIssues
            .Where(issue => issue is "html-too-large" or "html-cleaning-timeout").ToArray();
        var result = RequirementClassifier.Classify(priorIssues.Length > 0 ? null : message.Description, message.KeySkills, dictionary);
        message.Required = result.Required;
        message.Desired = result.Desired;
        message.Mentioned = result.Mentioned;
        message.StructureRecognized = result.StructureRecognized && priorIssues.Length == 0;
        message.CatalogVersion = dictionary.Version;
        message.ClassifierVersion = RequirementClassifier.Version;
        message.ClassificationIssues = priorIssues.Concat(result.Issues).Distinct().Order(StringComparer.Ordinal).ToArray();
        message.UnrecognizedTerms = result.UnrecognizedTerms;
    }
}
