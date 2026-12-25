using MarketAnalyticsService.Application.Interfaces;
using MarketAnalyticsService.Domain;

namespace MarketAnalyticsService.Application.Services;

public sealed class MarketService(IMarketSource source)
{
    public async Task<MarketStatistics> GetAsync(string direction, string level, string region, string type, string query, CancellationToken cancellation)
    {
        var historyTask = source.HistoryAsync(direction, cancellation);
        var catalogTask = source.CatalogAsync(cancellation);
        await Task.WhenAll(historyTask, catalogTask);
        var history = await historyTask;
        if (history.Length == 0)
            throw new MarketUnavailableException("Данные по этому направлению ещё не собраны. Статистика появится после завершения сбора вакансий.");
        try { return MarketCalculator.Calculate(history, await catalogTask, direction, level, region, type, query); }
        catch (InvalidDataException) { throw new MarketUnavailableException("Справочник навыков содержит неоднозначные названия. Статистика временно недоступна."); }
    }
}
