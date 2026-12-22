using AICompass.Api.Contracts;
using AICompass.Api.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AICompass.Api.Controllers;

[ApiController]
[Route("api/use-cases")]
public sealed class UseCasesController(AICompassDbContext dbContext) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<UseCaseDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<UseCaseDto>>> GetAll(CancellationToken cancellationToken)
    {
        var items = await dbContext.UseCases
            .AsNoTracking()
            .OrderBy(useCase => useCase.DisplayOrder)
            .ThenBy(useCase => useCase.Name)
            .Select(useCase => new UseCaseDto(
                useCase.Id,
                useCase.Name,
                useCase.Slug,
                useCase.Description))
            .ToListAsync(cancellationToken);

        return Ok(items);
    }
}
