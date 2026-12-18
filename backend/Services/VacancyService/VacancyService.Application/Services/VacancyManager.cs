
using VacancyService.Application.Dto;
using VacancyService.Application.Interfaces;
using VacancyService.Domain.Models;

namespace VacancyService.Application.Services;

public class VacancyManager(
    IVacancyRepository vacancyRepository,
    IVacancySnapshotRepository vacancySnapshotRepository,
    IVacancySkillRepository vacancySkillRepository)
{
    private readonly Dictionary<Guid, long> _snapshots = new();
    private readonly SemaphoreSlim _snapshotLock = new(1, 1);

    private async Task<long> GetSnapshotId(VacancyProcessedMessage message, CancellationToken cancellationToken)
    {
        await _snapshotLock.WaitAsync(cancellationToken);

        try
        {
            if (_snapshots.TryGetValue(message.Snapshot, out var snapshotId))
                return snapshotId;

            snapshotId = await vacancySnapshotRepository.AddSnapshot(
                new VacancySnapshot
                {
                    CollectedAt = message.CollectedAt.UtcDateTime
                },
                cancellationToken);

            _snapshots[message.Snapshot] = snapshotId;

            return snapshotId;
        }
        finally
        {
            _snapshotLock.Release();
        }
    }

    public async Task ProcessVacancy(VacancyProcessedMessage message, CancellationToken cancellationToken)
    {
        if (message.Snapshot == Guid.Empty)
        {
            throw new ArgumentException(
                $"Не указан Snapshot для вакансии {message.VacancyId}");
        }

        if (message.Directions.Count == 0 ||
            !long.TryParse(message.Directions[0], out var directionId))
        {
            throw new ArgumentException(
                $"Некорректное направление вакансии {message.VacancyId}");
        }

        if (string.IsNullOrWhiteSpace(message.VacancyId))
        {
            throw new ArgumentException("Не указан VacancyId");
        }

        var snapshotId = await GetSnapshotId(message, cancellationToken);

        long? regionId = long.TryParse(message.Area, out var parsedRegionId)
            ? parsedRegionId
            : null;

        var vacancy = new Vacancy
        {
            ExternalId = message.VacancyId,
            SnapshotId = snapshotId,
            DirectionId = directionId,
            RegionId = regionId,
            Title = message.Title,
            Employer = message.Employer,
            WorkFormat = message.WorkFormat,
            Experience = message.Experience,
            PublishedAt = message.PublishedAt?.UtcDateTime,
            Description = message.Description,
            Url = message.Url
        };

        await vacancyRepository.AddVacancies(new List<Vacancy> { vacancy }, cancellationToken);

        // TODO: После реализации SkillClient:
        // 1. Получить ID навыков из message.KeySkills.
        // 2. Создать VacancySkill для сохранённой вакансии.
        // 3. Сохранить навыки через vacancySkillRepository.
    }

    public async Task<IEnumerable<Vacancy>> GetVacancies(CancellationToken cancellationToken)
    {
        return await vacancyRepository.GetVacancies(cancellationToken);
    }

    public async Task DeleteVacancies(CancellationToken cancellationToken)
    {
        await vacancyRepository.DeleteVacancies(cancellationToken);
    }
}
