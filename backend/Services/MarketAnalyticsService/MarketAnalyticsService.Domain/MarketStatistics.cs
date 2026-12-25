using System.Text;
using System.Text.RegularExpressions;

namespace MarketAnalyticsService.Domain;

// Contracts of the HTTP sources; no references to another service's projects or database.
public sealed record MarketVacancy(string Id, string Direction, string Level, string Region, bool Remote,
    string[] Required, string[] Desired, string[] Mentioned, bool StructureRecognized = true, bool Excluded = false, string? AreaId = null,
    string[]? Levels = null, string? LevelSource = null, bool DirectionRelevant = true)
{
    public bool MatchesLevel(string selected) => selected == "all" || (Levels is null ? Level == selected :
        selected == "unspecified" ? Levels.Length == 0 : Levels.Contains(selected));
}
public sealed record MarketSnapshot(int SchemaVersion, string SnapshotId, DateTimeOffset CollectedAt, MarketVacancy[] Vacancies,
    string? ClassifierVersion = null, long? CatalogVersion = null, string? LevelClassifierVersion = null, string? DirectionClassifierVersion = null);
public sealed record MarketSkill(string Code, string Name, string[] Synonyms, string[] Directions);
public sealed record MarketCatalog(int SchemaVersion, long Version, MarketSkill[] Skills);
public sealed record SkillFrequency(string Skill, string Category, int Count, int? Delta);
public sealed record TrendValue(string Skill, string Category, int Count);
public sealed record MarketTrend(string SnapshotId, DateTimeOffset Date, TrendValue[] Values);
public sealed record MarketStatistics(string Direction, string Source, long CatalogVersion, string SnapshotId,
    DateTimeOffset SnapshotDate, DateTimeOffset? PreviousSnapshotDate, int UpdateIntervalDays,
    int Total, int ExcludedVacancies, int UnspecifiedLevelCount, string[] Regions,
    SkillFrequency[] Ranking, MarketTrend[] Trends, string? ClassifierVersion = null, string? LevelClassifierVersion = null, string? DirectionClassifierVersion = null);

public static partial class MarketCalculator
{
    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
    private static string Normalize(string term) => Spaces().Replace(term.Normalize(NormalizationForm.FormKC).Trim(), " ").ToUpperInvariant();
    public static MarketStatistics Calculate(MarketSnapshot[] history, MarketCatalog catalog,
        string direction, string level, string region, string type, string query, RegionScope? geography = null)
    {
        var codes = catalog.Skills.ToDictionary(skill => skill.Code, skill => skill.Name, StringComparer.Ordinal);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var skill in catalog.Skills)
            foreach (var term in skill.Synonyms.Prepend(skill.Name))
            {
                var key = Normalize(term);
                if (names.TryGetValue(key, out var existing) && existing != skill.Name)
                    throw new InvalidDataException("Ambiguous skill catalog.");
                names[key] = skill.Name;
            }
        string? Canonical(string term) => codes.GetValueOrDefault(term) ?? names.GetValueOrDefault(Normalize(term));
        geography ??= RegionScope.Legacy(region == "all" ? [] : [region]);
        bool InRegion(MarketVacancy job) => geography.Includes(job.Region, job.AreaId, job.Remote);
        MarketVacancy[] Scope(MarketSnapshot snapshot) => snapshot.Vacancies.Where(job => job.Direction == direction &&
            job.MatchesLevel(level) && InRegion(job)).ToArray();
        bool Eligible(MarketVacancy job) => job.DirectionRelevant && job.StructureRecognized && !job.Excluded && job.Required.All(term => Canonical(term) is not null);
        Dictionary<(string Skill, string Category), int> Count(MarketSnapshot snapshot)
        {
            var counts = new Dictionary<(string, string), int>();
            foreach (var job in Scope(snapshot).Where(Eligible))
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var (category, terms) in new[] { ("required", job.Required), ("desired", job.Desired), ("mentioned", job.Mentioned) })
                    foreach (var name in terms.Select(Canonical).OfType<string>().Where(seen.Add))
                        counts[(name, category)] = counts.GetValueOrDefault((name, category)) + 1;
            }
            return counts;
        }
        var snapshots = history.OrderByDescending(snapshot => snapshot.CollectedAt).ThenByDescending(snapshot => snapshot.SnapshotId, StringComparer.Ordinal).ToArray();
        var current = snapshots[0];
        // A new extraction policy/catalogue changes the measured population, not the market.
        // Start a new trend series instead of reporting that change as demand growth.
        snapshots = snapshots.Where(snapshot => snapshot.ClassifierVersion == current.ClassifierVersion &&
            snapshot.CatalogVersion == current.CatalogVersion &&
            snapshot.DirectionClassifierVersion == current.DirectionClassifierVersion &&
            (level == "all" || snapshot.LevelClassifierVersion == current.LevelClassifierVersion)).ToArray();
        var counts = snapshots.Select(Count).ToArray();
        var categories = new[] { "required", "desired", "mentioned" };
        // Demand is established by this direction's vacancies, even if a skill's
        // manually curated catalogue directions have not been updated yet.
        var ranking = catalog.Skills.Where(skill => skill.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(skill =>
            {
                var category = type == "all" ? categories.OrderByDescending(category => counts[0].GetValueOrDefault((skill.Name, category))).First() : type;
                var count = counts[0].GetValueOrDefault((skill.Name, category));
                return new SkillFrequency(skill.Name, category, count, counts.Length > 1 ? count - counts[1].GetValueOrDefault((skill.Name, category)) : null);
            }).Where(item => item.Count > 0).OrderByDescending(item => item.Count).ThenBy(item => item.Skill, StringComparer.Ordinal).Take(20).ToArray();
        var trendSkills = ranking.Take(2).ToArray();
        var trends = snapshots.Select((snapshot, index) => new MarketTrend(snapshot.SnapshotId, snapshot.CollectedAt,
            trendSkills.Select(skill => new TrendValue(skill.Skill, skill.Category, counts[index].GetValueOrDefault((skill.Skill, skill.Category)))).ToArray())).Reverse().ToArray();
        var scope = Scope(current);
        var regions = current.Vacancies.Where(job => job.Direction == direction).Select(job => job.Region)
            .Concat(current.Vacancies.Any(job => job.Direction == direction && job.Remote) ? ["Удалённая работа"] : [])
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        return new(direction, "vacancy-service", catalog.Version, current.SnapshotId, current.CollectedAt,
            snapshots.Length > 1 ? snapshots[1].CollectedAt : null, 5, scope.Count(Eligible), scope.Count(job => !Eligible(job)),
            current.Vacancies.Count(job => job.Direction == direction && job.MatchesLevel("unspecified") && InRegion(job) && Eligible(job)), regions, ranking, trends, current.ClassifierVersion, current.LevelClassifierVersion, current.DirectionClassifierVersion);
    }
}
