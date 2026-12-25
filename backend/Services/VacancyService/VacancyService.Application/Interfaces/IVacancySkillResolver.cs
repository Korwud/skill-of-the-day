using VacancyService.Application.Dto;
using VacancyService.Domain.Models;

namespace VacancyService.Application.Interfaces;

public interface IVacancySkillResolver
{
    Task<ResolvedVacancySkills> ResolveAsync(VacancyProcessedMessage message, string direction, CancellationToken cancellation);
}

public sealed class SkillsNotReadyException(string message, Exception? inner = null) : Exception(message, inner);
