using System.Net.Http.Json;
using System.Text.Json;
using VacancyService.Application.Dto;
using VacancyService.Application.Interfaces;
using VacancyService.Domain.Models;

namespace VacancyService.Infrastructure.Clients;

public sealed class HttpVacancySkillResolver(HttpClient client) : IVacancySkillResolver
{
    public async Task<ResolvedVacancySkills> ResolveAsync(VacancyProcessedMessage message, string direction, CancellationToken cancellation)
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
            if (result.Classification is { } classification &&
                (message.Source != "hh.ru" || message.ClassifierVersion is not ("hh-key-skills-v1" or "hh-key-skills-auto-v2") ||
                 message.DirectionRelevant != true || classification.ClassifierVersion != "hh-key-skills-auto-v2" ||
                 classification.CatalogVersion < 0 || !Terms(classification.Required) || !Terms(classification.UnrecognizedTerms) ||
                 classification.Issues is not { Length: <= 8 } || classification.Issues.Any(issue => issue is not ("no-key-skills" or "unresolved-key-skills")) ||
                 classification.Required.Distinct().Count() != classification.Required.Length ||
                 classification.StructureRecognized != (classification.Required.Length > 0 && classification.UnrecognizedTerms.Length == 0 && classification.Issues.Length == 0) ||
                 !classification.Required.Order(StringComparer.Ordinal).SequenceEqual(result.Skills.Where(skill => skill.Category == "required").Select(skill => skill.Code).Order(StringComparer.Ordinal))))
                throw new SkillsNotReadyException("Некорректный результат автоматического сопоставления навыков.");
            return new(result.Skills, result.Classification);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException ||
                                      error is OperationCanceledException && !cancellation.IsCancellationRequested)
        {
            throw new SkillsNotReadyException("Не удалось получить ID навыков из SkillService.", error);
        }
    }

    private static bool Terms(string[]? values) => values is { Length: <= 64 } &&
        values.All(value => !string.IsNullOrWhiteSpace(value) && value.Length <= 255);
    private sealed record Resolution(Guid Snapshot, string Direction, string VacancyId, ResolvedVacancySkill[] Skills,
        ResolvedKeySkills? Classification = null);
}
