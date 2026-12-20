using VacancyProcessingService.Domain.Classification;

namespace VacancyProcessingService.Application.Interfaces;

public interface ISkillCatalogSource
{
    Task<SkillDictionary> GetAsync(CancellationToken cancellation);
}

public sealed class SkillCatalogUnavailableException(string message, Exception? inner = null) : Exception(message, inner);
