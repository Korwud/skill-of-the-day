using VacancyCollectorService.Application.Models;

namespace VacancyCollectorService.Application.Interfaces;

public interface IVacancyCollectionService
{
    Task<CollectionResult> CollectAsync(CancellationToken cancellationToken, Guid? snapshotId = null);
}
