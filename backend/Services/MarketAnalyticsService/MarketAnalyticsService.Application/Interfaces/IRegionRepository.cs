using MarketAnalyticsService.Domain.Models;
using MarketAnalyticsService.Domain;

namespace MarketAnalyticsService.Application.Interfaces;

public interface IRegionRepository
{
    Task AddRegions(List<Region> regions, CancellationToken cancellationToken);
    
    Task<Region?> GetRegion(Int64 id, CancellationToken cancellationToken);

    Task DeleteRegions(CancellationToken cancellationToken);
    Task<RegionCatalog> CatalogAsync(CancellationToken cancellationToken);
    Task<RegionResolution> ResolveAsync(string[] regions, CancellationToken cancellationToken);
}
