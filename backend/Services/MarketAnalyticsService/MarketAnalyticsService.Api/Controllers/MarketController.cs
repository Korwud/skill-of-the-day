using MarketAnalyticsService.Application.Services;
using MarketAnalyticsService.Domain;
using Microsoft.AspNetCore.Mvc;

namespace MarketAnalyticsService.Api.Controllers;

[ApiController]
[Route("market")]
public sealed class MarketController(MarketService service) : ControllerBase
{
    [HttpGet("statistics")]
    [ProducesResponseType<MarketStatistics>(200)]
    [ProducesResponseType<ProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(503)]
    public async Task<IActionResult> Statistics(string direction = "analyst", string level = "all", string region = "all", string type = "all", string? q = null)
    {
        if (Request.Query.Any(pair => pair.Key is not ("direction" or "level" or "region" or "type" or "q") || pair.Value.Count != 1) ||
            Request.Query.Any(pair => pair.Key != "q" && string.IsNullOrWhiteSpace(pair.Value.ToString())) ||
            direction is not ("analyst" or "csharp" or "qa") || level is not ("all" or "intern" or "junior" or "middle" or "senior" or "unspecified") ||
            type is not ("all" or "required" or "desired" or "mentioned") || !RegionSelections.Valid([region]) || q?.Length > 120)
            return Problem(statusCode: 400, title: "Проверьте направление, уровень, регион, тип требования и строку поиска.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(HttpContext.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try { return Ok(await service.GetAsync(direction, level, region, type, q?.Trim() ?? "", timeout.Token)); }
        catch (InvalidRegionSelectionException error) { return Problem(statusCode: 400, title: error.Message); }
        catch (OperationCanceledException) when (!HttpContext.RequestAborted.IsCancellationRequested)
        { return Problem(statusCode: 503, title: "Источник статистики не ответил вовремя. Повторите загрузку позже."); }
    }
}
