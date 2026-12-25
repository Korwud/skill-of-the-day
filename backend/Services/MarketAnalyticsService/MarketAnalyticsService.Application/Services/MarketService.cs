using MarketAnalyticsService.Application.Interfaces;
using MarketAnalyticsService.Domain;

namespace MarketAnalyticsService.Application.Services;

public sealed class MarketService(IMarketSource source, IRegionRepository regions)
{
    public async Task<MarketStatistics> GetAsync(string direction, string level, string region, string type, string query, CancellationToken cancellation)
    {
        var historyTask = source.HistoryAsync(direction, cancellation);
        var catalogTask = source.CatalogAsync(cancellation);
        await Task.WhenAll(historyTask, catalogTask);
        var history = await historyTask;
        if (history.Length == 0)
            throw new MarketUnavailableException("Данные по этому направлению ещё не собраны. Статистика появится после завершения сбора вакансий.");
        RegionScope? scope = null;
        if (region.StartsWith("hh:", StringComparison.Ordinal))
        {
            var resolution = await regions.ResolveAsync([region], cancellation);
            if (resolution.Invalid.Length > 0) throw new InvalidRegionSelectionException();
            scope = new(resolution.AreaIds, resolution.Names, [], false, false);
        }
        try { return MarketCalculator.Calculate(history, await catalogTask, direction, level, region, type, query, scope); }
        catch (InvalidDataException) { throw new MarketUnavailableException("Справочник навыков содержит неоднозначные названия. Статистика временно недоступна."); }
    }
}
