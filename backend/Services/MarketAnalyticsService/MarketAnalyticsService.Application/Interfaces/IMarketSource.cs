using MarketAnalyticsService.Domain;

namespace MarketAnalyticsService.Application.Interfaces;

public interface IMarketSource
{
    Task<MarketSnapshot[]> HistoryAsync(string direction, CancellationToken cancellation);
    Task<MarketCatalog> CatalogAsync(CancellationToken cancellation);
}
public sealed class MarketUnavailableException(string message) : Exception(message);
