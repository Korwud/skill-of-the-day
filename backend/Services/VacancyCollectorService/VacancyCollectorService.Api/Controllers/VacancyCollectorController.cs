using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VacancyCollectorService.Application.Exceptions;
using VacancyCollectorService.Infrastructure;

namespace VacancyCollectorService.Api.Controllers;

[ApiController, Authorize(Policy = "Admin"), Route("collection/admin")]
public sealed class VacancyCollectorController(CollectionCoordinator coordinator) : ControllerBase
{
    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken cancellation) => Request.Query.Count > 0
        ? Problem(statusCode: 400, title: "Статус сбора не принимает параметры.")
        : Ok(await coordinator.StatusAsync(cancellation));

    [HttpPost("runs"), HttpPost("/api/v1/collector/collect")]
    public async Task<IActionResult> Run(CancellationToken cancellation)
    {
        if (Request.Query.Count > 0 || Request.ContentLength > 0 || Request.Headers.ContainsKey("Transfer-Encoding"))
            return Problem(statusCode: 400, title: "Запуск сбора не принимает параметры.");
        try { return Accepted(await coordinator.RequestAsync(Guid.Parse(User.FindFirstValue("sub")!), cancellation)); }
        catch (CollectionAlreadyRunningException) { return Problem(statusCode: 409, title: "Сбор уже поставлен в очередь или выполняется. Обновите статус."); }
    }
}
