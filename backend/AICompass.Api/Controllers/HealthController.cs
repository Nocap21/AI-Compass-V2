using AICompass.Api.Data;
using Microsoft.AspNetCore.Mvc;

namespace AICompass.Api.Controllers;

[ApiController]
[Route("api/health")]
public sealed class HealthController(
    AICompassDbContext dbContext,
    ILogger<HealthController> logger) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<HealthResponse>(StatusCodes.Status200OK)]
    public ActionResult<HealthResponse> Get()
    {
        return Ok(new HealthResponse("Healthy", "AI Compass V2 API"));
    }

    [HttpGet("ready")]
    [ProducesResponseType<HealthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<HealthResponse>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<HealthResponse>> Ready(CancellationToken cancellationToken)
    {
        try
        {
            if (await dbContext.Database.CanConnectAsync(cancellationToken))
            {
                return Ok(new HealthResponse("Ready", "AI Compass V2 API"));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Readiness check failed while verifying database connectivity.");
        }

        return StatusCode(
            StatusCodes.Status503ServiceUnavailable,
            new HealthResponse("Unhealthy", "AI Compass V2 API"));
    }
}

public sealed record HealthResponse(string Status, string Application);
