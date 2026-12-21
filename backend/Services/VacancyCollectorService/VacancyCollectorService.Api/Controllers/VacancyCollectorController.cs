using Microsoft.AspNetCore.Mvc;
using VacancyCollectorService.Application.Exceptions;
using VacancyCollectorService.Application.Interfaces;
using System.Net;

namespace VacancyCollectorService.Api.Controllers;

[ApiController]
[Route("api/v1/collector")]
public class VacancyCollectorController(IVacancyCollectionService collectionService) : ControllerBase
{
    [HttpPost("collect")]
    public async Task<IActionResult> Collect(CancellationToken cancellationToken)
    {
        try
        {
            var result = await collectionService.CollectAsync(cancellationToken);

            return Ok(result);
        }
        catch (CollectionAlreadyRunningException exception)
        {
            return Conflict(new { message = exception.Message });
        }
        catch (HttpRequestException exception)
        {
            return Problem(statusCode: 503, title: exception.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized
                ? "HH API отклонил запрос. Проверьте доступ приложения, HH_USER_AGENT и HH_AUTHORIZATION."
                : "HH API временно недоступен. Сбор не завершён; повторите позже.");
        }
    }
}
