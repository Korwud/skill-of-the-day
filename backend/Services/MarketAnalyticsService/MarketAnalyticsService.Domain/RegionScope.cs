namespace MarketAnalyticsService.Domain;

// IDs distinguish equal place names; only ID-less historical records use a
// dictionary-verified fallback. Remote work remains a union with selected places.
public sealed class RegionScope(string[] areaIds, string[] names, string[] legacyNames, bool unrestricted, bool remote)
{
    private readonly HashSet<string> ids = new(areaIds, StringComparer.Ordinal);
    private readonly HashSet<string> fallback = new(names, StringComparer.Ordinal);
    private readonly HashSet<string> legacy = new(legacyNames, StringComparer.Ordinal);
    public bool Includes(string region, string? areaId, bool isRemote) => unrestricted || remote && isRemote ||
        (areaId is not null ? ids.Contains(areaId) || legacy.Contains(region) : fallback.Contains(region));
    public static RegionScope Legacy(string[] selected)
    {
        if (selected.Any(value => value.StartsWith("hh:", StringComparison.Ordinal)))
            throw new InvalidDataException("Region IDs must be resolved through the geography service.");
        var names = selected.Where(value => value != "Удалённая работа").ToArray();
        return new([], names, names, selected.Length == 0, selected.Contains("Удалённая работа"));
    }
}
