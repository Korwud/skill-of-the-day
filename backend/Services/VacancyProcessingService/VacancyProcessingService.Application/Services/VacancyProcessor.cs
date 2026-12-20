using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using VacancyProcessingService.Application.Interfaces;
using VacancyProcessingService.Application.Models;
using VacancyProcessingService.Domain.Messages;

namespace VacancyProcessingService.Application.Services;

public class VacancyProcessor : IVacancyProcessor
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    public VacancyProcessedMessage Process(VacancyRawMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.Snapshot == Guid.Empty || message.CollectedAt <= DateTime.UnixEpoch || string.IsNullOrWhiteSpace(message.Direction))
            throw new ArgumentException("Не указаны Snapshot, CollectedAt и Direction.");
        if (message.Type == "snapshot-completed")
        {
            if (message.ExpectedVacancies is not (>= 0 and <= 10000))
                throw new ArgumentException("Некорректное число вакансий в маркере среза.");
            return new VacancyProcessedMessage
            {
                Type = message.Type, Snapshot = message.Snapshot, Direction = message.Direction,
                CollectedAt = message.CollectedAt, ProcessedAt = DateTime.UtcNow,
                ExpectedVacancies = message.ExpectedVacancies, Source = message.Source
            };
        }
        if (message.Type != "vacancy") throw new ArgumentException("Неизвестный тип сообщения.");

        if (string.IsNullOrWhiteSpace(message.VacancyJson))
            throw new ArgumentException(
                "VacancyJson не может быть пустым.",
                nameof(message));

        if (string.IsNullOrWhiteSpace(message.DetailsJson))
            throw new ArgumentException(
                "DetailsJson не может быть пустым.",
                nameof(message));

        var vacancy = JsonSerializer.Deserialize<VacancyApiDto>(
            message.VacancyJson,
            JsonOptions);
        
        var details = JsonSerializer.Deserialize<VacancyDetailsDto>(
            message.DetailsJson,
            JsonOptions);

        if (vacancy is null || details is null)
            throw new JsonException("Не удалось десериализовать данные вакансии.");

        if (string.IsNullOrWhiteSpace(vacancy.Name))
            throw new JsonException("У вакансии отсутствует название.");

        return new VacancyProcessedMessage
        {
            Snapshot = message.Snapshot,
            VacancyId = !string.IsNullOrWhiteSpace(message.VacancyId)
                ? message.VacancyId
                : vacancy.Id ?? string.Empty,

            Direction = message.Direction,
            Directions = details.Directions?.Select(direction => direction.Id) ?? [],
            CollectedAt = message.CollectedAt,
            ProcessedAt = DateTime.UtcNow,
            Source = message.Source,

            Title = vacancy.Name,
            Description = CleanHtml(details.Description),

            Employer = vacancy.Employer?.Name,
            Area = vacancy.Area?.Id,
            Region = vacancy.Area?.Name,
            Remote = vacancy.WorkFormat.Any(format => format.Id == "REMOTE"),

            Experience = vacancy.Experience?.Name,
            Employment = vacancy.EmploymentForm?.Name,

            WorkFormat = string.Join(
                ", ",
                vacancy.WorkFormat
                    .Where(x => !string.IsNullOrWhiteSpace(x.Name))
                    .Select(x => x.Name)),

            SalaryFrom  = details.SalaryRange?.From,
            SalaryTo = details.SalaryRange?.To,
            SalaryCurrency = details.SalaryRange?.Currency,
            SalaryGross = details.SalaryRange?.Gross,

            KeySkills = details.KeySkills
                .Where(skill => !string.IsNullOrWhiteSpace(skill.Name))
                .Select(skill => skill.Name!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),

            PublishedAt = vacancy.PublishedAt,
            Url = vacancy.AlternateUrl
        };
    }

    private static string? CleanHtml(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return null;
        
        var text = Regex.Replace(
            html,
            @"<br\s*/?>|</p>|</div>|</li>|</h[1-6]>",
            "\n",
            RegexOptions.IgnoreCase);
        
        text = Regex.Replace(text, @"<[^>]+>", string.Empty);
        
        text = WebUtility.HtmlDecode(text);
        
        var lines = text
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => Regex.Replace(line, @"\s+", " ").Trim())
            .Where(line => !string.IsNullOrWhiteSpace(line));

        var result = string.Join(Environment.NewLine, lines);

        return string.IsNullOrWhiteSpace(result) ? null : result;
    }
}
