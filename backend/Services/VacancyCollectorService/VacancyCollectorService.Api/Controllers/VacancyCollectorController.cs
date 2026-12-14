using Microsoft.AspNetCore.Mvc;
using VacancyCollectorService.Application.Exceptions;
using VacancyCollectorService.Application.Interfaces;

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
    }
}