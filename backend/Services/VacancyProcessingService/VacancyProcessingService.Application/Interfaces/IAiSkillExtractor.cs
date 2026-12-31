using VacancyProcessingService.Domain.Classification;

namespace VacancyProcessingService.Application.Interfaces;

public sealed record AiSkillCandidate(string Name, string Category, string Evidence, string? CanonicalCode);
public sealed record AiExtraction(string Status, AiSkillCandidate[] Skills, string? Issue = null);

public interface IAiSkillExtractor
{
    Task<AiExtraction> ExtractAsync(string title, string description, SkillDictionary dictionary, CancellationToken cancellation);
}
