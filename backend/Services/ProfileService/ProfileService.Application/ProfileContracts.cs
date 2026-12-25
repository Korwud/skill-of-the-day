using System.Text.Json.Serialization;
using ProfileService.Domain;

namespace ProfileService.Application;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveProfileRequest(string? Direction, string? Level, string[]? Regions, string[]? Skills, long Version);

public interface IProfileRepository
{
    Task<UserProfile?> GetAsync(Guid userId, CancellationToken cancellation);
    Task<UserProfile?> SaveAsync(Guid userId, SaveProfileRequest request, CancellationToken cancellation);
    Task DeleteAsync(Guid userId, CancellationToken cancellation);
    Task DeleteAccountAsync(Guid userId, CancellationToken cancellation);
}

public sealed class DeletedProfileOwnerException : Exception { }

// Direction/region ownership stays with dictionary services; skill values come from SkillService.
public static class ProfileCatalog
{
    public static readonly string[] Directions = ["analyst", "csharp", "qa"];
    public static readonly string[] Levels = ["all", "intern", "junior", "middle", "senior", "unspecified"];

    public static Dictionary<string, string[]> Validate(SaveProfileRequest request, IEnumerable<string> skillNames)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.Direction is null || !Directions.Contains(request.Direction)) errors["direction"] = ["Выберите поддерживаемое направление."];
        if (request.Level is null || !Levels.Contains(request.Level)) errors["level"] = ["Выберите поддерживаемый уровень."];
        if (request.Regions is null || request.Regions.Length > 50 || request.Regions.Any(region => string.IsNullOrWhiteSpace(region) || region.Length > 255 || region.Any(char.IsControl) ||
            region.StartsWith("hh:", StringComparison.Ordinal) && (!long.TryParse(region.AsSpan(3), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0 || region != "hh:" + id.ToString(System.Globalization.CultureInfo.InvariantCulture))))
            errors["regions"] = ["Выберите до 50 регионов. Без выбора учитываются все регионы собранных вакансий."];
        var skills = skillNames.ToHashSet(StringComparer.Ordinal);
        if (request.Skills is null || request.Skills.Length > skills.Count || request.Skills.Any(skill => skill is null || !skills.Contains(skill)))
            errors["skills"] = ["Выберите навыки из справочника."];
        if (request.Version < 0 || request.Version == long.MaxValue) errors["version"] = ["Некорректная версия профиля."];
        return errors;
    }
}
