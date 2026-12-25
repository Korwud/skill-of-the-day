namespace MarketAnalyticsService.Domain.Models;

public class Region
{
    public long Id { get; set; }
    public string Name { get; set; } = String.Empty;
    public long? ParentId { get; set; }
    public long[] Ancestors { get; set; } = [];
    public string[] Path { get; set; } = [];
}
