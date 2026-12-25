using System.Text.Json.Serialization;

namespace MarketAnalyticsService.Domain;

public sealed record RegionEntry(string Id, string Name, string? ParentId, string[] Ancestors, string[] Path);
public sealed record RegionCatalog(int SchemaVersion, long Version, RegionEntry[] Regions);
public sealed record RegionResolution(int SchemaVersion, long Version, string[] AreaIds, string[] Names, string[] Invalid);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ResolveRegionsRequest(string[]? Regions);
public sealed class RegionCatalogUnavailableException() : Exception("Справочник регионов ещё не загружен или временно недоступен.");
public sealed class InvalidRegionSelectionException() : Exception("Регион отсутствует в справочнике. Обновите выбор региона.");

public static class RegionSelections
{
    public const string Remote = "Удалённая работа";
    public static bool Valid(string[]? values) => values is { Length: <= 50 } &&
        values.All(value => !string.IsNullOrWhiteSpace(value) && value.Length <= 255 && !value.Any(char.IsControl) &&
            (!value.StartsWith("hh:", StringComparison.Ordinal) || Id(value) is not null));
    public static long? Id(string value) => value.StartsWith("hh:", StringComparison.Ordinal) &&
        long.TryParse(value.AsSpan(3), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) &&
        id > 0 && value == "hh:" + id.ToString(System.Globalization.CultureInfo.InvariantCulture) ? id : null;
}
