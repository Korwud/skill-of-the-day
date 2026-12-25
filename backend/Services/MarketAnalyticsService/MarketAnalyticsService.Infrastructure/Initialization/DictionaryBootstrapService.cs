using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MarketAnalyticsService.Infrastructure.Initialization;

public sealed class DictionaryBootstrapService(
    DictionaryInitializer initializer,
    IOptions<DictionaryBootstrapOptions> options,
    ILogger<DictionaryBootstrapService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) return;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await initializer.EnsureInitializedAsync(stoppingToken))
                {
                    logger.LogInformation("HH dictionaries are ready; automatic initialization finished");
                    return;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                logger.LogWarning("HH dictionary initialization unavailable ({ErrorType})", error.GetType().Name);
            }

            logger.LogInformation("Retrying HH dictionary initialization in {RetryDelaySeconds} seconds", options.Value.RetryDelaySeconds);
            try { await Task.Delay(TimeSpan.FromSeconds(options.Value.RetryDelaySeconds), stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
        }
    }
}
