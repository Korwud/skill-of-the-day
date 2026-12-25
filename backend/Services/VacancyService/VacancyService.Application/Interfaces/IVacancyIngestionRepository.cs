using VacancyService.Application.Dto;
using VacancyService.Domain.Models;

namespace VacancyService.Application.Interfaces;

public interface IVacancyIngestionRepository
{
    Task StoreAsync(VacancyProcessedMessage message, string direction, ResolvedVacancySkill[] skills, CancellationToken cancellation);
    Task<SnapshotDocument?> LatestAsync(string direction, CancellationToken cancellation);
    Task<SnapshotDocument[]> HistoryAsync(string direction, int limit, CancellationToken cancellation);
    Task<bool> IsReadyAsync(CancellationToken cancellation);
}
