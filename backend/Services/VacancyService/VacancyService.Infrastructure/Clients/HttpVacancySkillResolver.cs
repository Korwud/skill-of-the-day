using System.Net.Http.Json;
using System.Text.Json;
using VacancyService.Application.Dto;
using VacancyService.Application.Interfaces;
using VacancyService.Domain.Models;

namespace VacancyService.Infrastructure.Clients;

public sealed class HttpVacancySkillResolver(HttpClient client) : IVacancySkillResolver
{
    public async Task<ResolvedVacancySkill[]> ResolveAsync(VacancyProcessedMessage message, string direction, CancellationToken cancellation)
    {
        try
        {
            using var response = await client.PostAsJsonAsync("internal/skills/vacancies/resolve",
                new { message.Snapshot, Direction = direction, message.VacancyId }, cancellation);
            if (!response.IsSuccessStatusCode)
                throw new SkillsNotReadyException($"SkillService вернул {(int)response.StatusCode}; вакансия пока не сохранена.");
            var result = await response.Content.ReadFromJsonAsync<Resolution>(cancellation);
            if (result is null || result.Snapshot != message.Snapshot || result.Direction != direction ||
                result.VacancyId != message.VacancyId || result.Skills is null || result.Skills.Length > 256 ||
                result.Skills.Any(skill => skill is null || skill.Id <= 0 || string.IsNullOrWhiteSpace(skill.Code) ||
                    skill.Code.Length > 64 || skill.Category is not ("required" or "desired" or "mentioned")) ||
                result.Skills.Select(skill => skill.Id).Distinct().Count() != result.Skills.Length ||
                result.Skills.Select(skill => skill.Code).Distinct().Count() != result.Skills.Length)
                throw new SkillsNotReadyException("Некорректный ответ SkillService.");
            if (message.ClassifierVersion is not null)
            {
                var categories = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (terms, category) in new[]
                {
                    (message.Required, "required"), (message.Desired, "desired"), (message.Mentioned, "mentioned")
                })
                    foreach (var code in terms) categories.TryAdd(code, category);
                if (categories.Any(pair => !result.Skills.Any(skill => skill.Code == pair.Key && skill.Category == pair.Value)))
                    throw new SkillsNotReadyException("SkillService вернул неполный набор ID навыков.");
            }
            return result.Skills;
        }
        catch (Exception error) when (error is HttpRequestException or JsonException ||
                                      error is OperationCanceledException && !cancellation.IsCancellationRequested)
        {
            throw new SkillsNotReadyException("Не удалось получить ID навыков из SkillService.", error);
        }
    }

    private sealed record Resolution(Guid Snapshot, string Direction, string VacancyId, ResolvedVacancySkill[] Skills);
}
