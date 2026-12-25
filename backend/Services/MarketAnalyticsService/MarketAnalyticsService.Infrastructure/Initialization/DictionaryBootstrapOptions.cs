namespace MarketAnalyticsService.Infrastructure.Initialization;

public sealed class DictionaryBootstrapOptions
{
    public bool Enabled { get; set; } = true;
    public int RetryDelaySeconds { get; set; } = 60;
}
