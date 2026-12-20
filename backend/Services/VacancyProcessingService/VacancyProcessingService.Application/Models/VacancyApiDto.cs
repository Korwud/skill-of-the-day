using System.Text.Json.Serialization;
using VacancyProcessingService.Domain.Converters;

namespace VacancyProcessingService.Application.Models;

public class VacancyApiDto
{
    public string? Id { get; set; }
    public string? Name { get; set; }

    [JsonPropertyName("alternate_url")]
    public string? AlternateUrl { get; set; }

    [JsonPropertyName("published_at")]
    [JsonConverter(typeof(HhDateTimeConverter))]
    public DateTimeOffset? PublishedAt { get; set; }

    public VacancyEmployerDto? Employer { get; set; }
    public VacancyAreaDto? Area { get; set; }
    public VacancyNamedValueDto? Experience { get; set; }

    [JsonPropertyName("employment_form")]
    public VacancyNamedValueDto? EmploymentForm { get; set; }

    [JsonPropertyName("work_format")]
    public List<VacancyNamedValueDto> WorkFormat { get; set; } = [];

    [JsonPropertyName("work_schedule_by_days")]
    public List<VacancyNamedValueDto> WorkScheduleByDays { get; set; } = [];
}

public class VacancyEmployerDto
{
    public string? Name { get; set; }
}

public class VacancyAreaDto
{
    public string? Id { get; set; }
    public string? Name { get; set; }
}

public class VacancyNamedValueDto
{
    public string? Id { get; set; }

    public string? Name { get; set; }
}

public class VacancySalaryRangeDto
{
    public decimal? From { get; set; }

    public decimal? To { get; set; }

    public string? Currency { get; set; }

    public bool? Gross { get; set; }
}

public class VacancySkillDto
{
    public string? Name { get; set; }
}
