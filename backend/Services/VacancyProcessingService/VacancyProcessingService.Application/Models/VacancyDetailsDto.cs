using System.Text.Json.Serialization;

namespace VacancyProcessingService.Application.Models;

public class VacancyDetailsDto
{
    public string? Description { get; set; }
    
    [JsonPropertyName("key_skills")]
    public List<VacancySkillDto> KeySkills { get; set; } = [];
    
    [JsonPropertyName("salary_range")]
    public VacancySalaryRangeDto? SalaryRange { get; set; }
}