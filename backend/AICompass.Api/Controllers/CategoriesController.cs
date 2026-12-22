using AICompass.Api.Contracts;
using AICompass.Api.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AICompass.Api.Controllers;

[ApiController]
[Route("api/categories")]
public sealed class CategoriesController(AICompassDbContext dbContext) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<PublicCategoryDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PublicCategoryDto>>> GetAll(
        CancellationToken cancellationToken)
    {
        var categories = await dbContext.Categories
            .AsNoTracking()
            .Where(category => category.IsActive)
            .OrderBy(category => category.Name)
            .ThenBy(category => category.Id)
            .Select(category => new PublicCategoryDto(
                category.Id,
                category.Name,
                category.Slug,
                category.Description))
            .ToListAsync(cancellationToken);

        return Ok(categories);
    }
}
