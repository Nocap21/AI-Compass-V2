using System.IdentityModel.Tokens.Jwt;
using AICompass.Api.Contracts;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AICompass.Api.Controllers;

[ApiController]
[Route("api/collections")]
[Authorize]
public sealed class CollectionsController(
    AICompassDbContext dbContext,
    TimeProvider timeProvider,
    ILogger<CollectionsController> logger) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<CollectionSummaryDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<CollectionSummaryDto>>> GetAll(CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var collections = await dbContext.Collections
            .AsNoTracking()
            .Where(collection => collection.UserId == userId)
            .OrderByDescending(collection => collection.UpdatedAt)
            .ThenBy(collection => collection.Name)
            .Select(collection => new
            {
                collection.Id,
                collection.Name,
                collection.Description,
                collection.CreatedAt,
                collection.UpdatedAt,
                ToolSlugs = collection.Items
                    .Where(item =>
                        item.AiTool.VerificationStatus == VerificationStatus.Verified &&
                        item.AiTool.ApprovalStatus == ApprovalStatus.Approved &&
                        item.AiTool.IsPublished)
                    .OrderBy(item => item.AddedAt)
                    .Select(item => item.AiTool.Slug)
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        var result = collections
            .Select(collection => new CollectionSummaryDto(
                collection.Id,
                collection.Name,
                collection.Description,
                collection.ToolSlugs.Count,
                collection.ToolSlugs,
                collection.CreatedAt,
                collection.UpdatedAt))
            .ToList();

        return Ok(result);
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType<CollectionDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<CollectionDetailDto>> GetById(int id, CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var collection = await GetOwnedCollectionDetailAsync(id, userId, cancellationToken);
        return collection is null ? CollectionNotFound() : Ok(collection);
    }

    [HttpPost]
    [ProducesResponseType<CollectionDetailDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<CollectionDetailDto>> Create(
        CollectionUpsertRequest request,
        CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        if (!ValidateCollectionRequest(request))
        {
            return ValidationProblem(ModelState);
        }

        var now = timeProvider.GetUtcNow();
        var collection = new Collection
        {
            UserId = userId,
            Name = request.Name.Trim(),
            Description = CleanOptional(request.Description),
            CreatedAt = now,
            UpdatedAt = now,
        };

        dbContext.Collections.Add(collection);
        await dbContext.SaveChangesAsync(cancellationToken);

        var detail = new CollectionDetailDto(
            collection.Id,
            collection.Name,
            collection.Description,
            0,
            collection.CreatedAt,
            collection.UpdatedAt,
            []);

        return CreatedAtAction(nameof(GetById), new { id = collection.Id }, detail);
    }

    [HttpPut("{id:int}")]
    [ProducesResponseType<CollectionDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<CollectionDetailDto>> Update(
        int id,
        CollectionUpsertRequest request,
        CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        if (!ValidateCollectionRequest(request))
        {
            return ValidationProblem(ModelState);
        }

        var collection = await dbContext.Collections
            .SingleOrDefaultAsync(item => item.Id == id && item.UserId == userId, cancellationToken);

        if (collection is null)
        {
            return CollectionNotFound();
        }

        collection.Name = request.Name.Trim();
        collection.Description = CleanOptional(request.Description);
        collection.UpdatedAt = timeProvider.GetUtcNow();

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return CollectionNotFound();
        }

        var detail = await GetOwnedCollectionDetailAsync(id, userId, cancellationToken);
        return Ok(detail);
    }

    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var collection = await dbContext.Collections
            .SingleOrDefaultAsync(item => item.Id == id && item.UserId == userId, cancellationToken);

        if (collection is null)
        {
            return CollectionNotFound();
        }

        dbContext.Collections.Remove(collection);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return CollectionNotFound();
        }

        return NoContent();
    }

    [HttpPost("{id:int}/tools/{toolSlug}")]
    [ProducesResponseType<CollectionToolItemDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<CollectionToolItemDto>> AddTool(
        int id,
        string toolSlug,
        CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var collection = await dbContext.Collections
            .SingleOrDefaultAsync(item => item.Id == id && item.UserId == userId, cancellationToken);

        if (collection is null)
        {
            return CollectionNotFound();
        }

        var normalizedSlug = toolSlug.Trim();
        var tool = await GetPublicTools()
            .Where(item => item.Slug == normalizedSlug)
            .Select(item => new
            {
                item.Id,
                item.Name,
                item.Slug,
                item.ShortDescription,
                item.OfficialUrl,
                item.LogoUrl,
                Category = item.Category != null && item.Category.IsActive
                    ? new PublicCategoryDto(
                        item.Category.Id,
                        item.Category.Name,
                        item.Category.Slug,
                        item.Category.Description)
                    : null,
                item.CreatedAt,
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (tool is null)
        {
            return Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "AI tool not found",
                detail: "The requested public AI tool was not found.");
        }

        var alreadyExists = await dbContext.CollectionItems
            .AsNoTracking()
            .AnyAsync(item => item.CollectionId == collection.Id && item.AiToolId == tool.Id, cancellationToken);

        if (alreadyExists)
        {
            return DuplicateMembershipConflict();
        }

        var now = timeProvider.GetUtcNow();
        var entry = new CollectionItem
        {
            CollectionId = collection.Id,
            AiToolId = tool.Id,
            AddedAt = now,
        };
        collection.UpdatedAt = now;
        dbContext.CollectionItems.Add(entry);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintCollision(exception, "UX_CollectionItems_CollectionId_AiToolId"))
        {
            logger.LogInformation("Concurrent duplicate collection item insert blocked for collection {CollectionId} and tool {ToolSlug}.", id, tool.Slug);
            return DuplicateMembershipConflict();
        }

        var dto = new CollectionToolItemDto(
            tool.Id,
            tool.Name,
            tool.Slug,
            tool.ShortDescription,
            tool.OfficialUrl,
            tool.LogoUrl,
            tool.Category,
            tool.CreatedAt,
            entry.AddedAt);

        return CreatedAtAction(nameof(GetById), new { id = collection.Id }, dto);
    }

    [HttpDelete("{id:int}/tools/{toolSlug}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> RemoveTool(
        int id,
        string toolSlug,
        CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var collection = await dbContext.Collections
            .SingleOrDefaultAsync(item => item.Id == id && item.UserId == userId, cancellationToken);

        if (collection is null)
        {
            return CollectionNotFound();
        }

        var normalizedSlug = toolSlug.Trim();
        var entry = await dbContext.CollectionItems
            .SingleOrDefaultAsync(
                item => item.CollectionId == id && item.AiTool.Slug == normalizedSlug,
                cancellationToken);

        if (entry is null)
        {
            return Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Collection item not found",
                detail: "The requested tool is not in this collection.");
        }

        dbContext.CollectionItems.Remove(entry);
        collection.UpdatedAt = timeProvider.GetUtcNow();
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Collection item not found",
                detail: "The requested tool is not in this collection.");
        }

        return NoContent();
    }

    private string? GetAuthenticatedUserId()
    {
        var userId = User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
        return string.IsNullOrWhiteSpace(userId) ? null : userId;
    }

    private IQueryable<AiTool> GetPublicTools() => dbContext.AiTools
        .AsNoTracking()
        .Where(tool =>
            tool.VerificationStatus == VerificationStatus.Verified &&
            tool.ApprovalStatus == ApprovalStatus.Approved &&
            tool.IsPublished);

    private async Task<CollectionDetailDto?> GetOwnedCollectionDetailAsync(
        int id,
        string userId,
        CancellationToken cancellationToken)
    {
        var collection = await dbContext.Collections
            .AsNoTracking()
            .Where(item => item.Id == id && item.UserId == userId)
            .Select(item => new
            {
                item.Id,
                item.Name,
                item.Description,
                item.CreatedAt,
                item.UpdatedAt,
                Items = item.Items
                    .Where(entry =>
                        entry.AiTool.VerificationStatus == VerificationStatus.Verified &&
                        entry.AiTool.ApprovalStatus == ApprovalStatus.Approved &&
                        entry.AiTool.IsPublished)
                    .OrderByDescending(entry => entry.AddedAt)
                    .ThenBy(entry => entry.Id)
                    .Select(entry => new CollectionToolItemDto(
                        entry.AiTool.Id,
                        entry.AiTool.Name,
                        entry.AiTool.Slug,
                        entry.AiTool.ShortDescription,
                        entry.AiTool.OfficialUrl,
                        entry.AiTool.LogoUrl,
                        entry.AiTool.Category != null && entry.AiTool.Category.IsActive
                            ? new PublicCategoryDto(
                                entry.AiTool.Category.Id,
                                entry.AiTool.Category.Name,
                                entry.AiTool.Category.Slug,
                                entry.AiTool.Category.Description)
                            : null,
                        entry.AiTool.CreatedAt,
                        entry.AddedAt))
                    .ToList(),
            })
            .SingleOrDefaultAsync(cancellationToken);

        return collection is null
            ? null
            : new CollectionDetailDto(
                collection.Id,
                collection.Name,
                collection.Description,
                collection.Items.Count,
                collection.CreatedAt,
                collection.UpdatedAt,
                collection.Items);
    }

    private bool ValidateCollectionRequest(CollectionUpsertRequest request)
    {
        var trimmedName = request.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmedName))
        {
            ModelState.AddModelError(nameof(request.Name), "Collection name is required.");
        }
        else if (trimmedName.Length > Collection.NameMaxLength)
        {
            ModelState.AddModelError(
                nameof(request.Name),
                $"Collection name must be {Collection.NameMaxLength} characters or fewer.");
        }

        var trimmedDescription = request.Description?.Trim();
        if (!string.IsNullOrEmpty(trimmedDescription) && trimmedDescription.Length > Collection.DescriptionMaxLength)
        {
            ModelState.AddModelError(
                nameof(request.Description),
                $"Collection description must be {Collection.DescriptionMaxLength} characters or fewer.");
        }

        return ModelState.IsValid;
    }

    private static string? CleanOptional(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private ObjectResult CollectionNotFound() => Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Collection not found",
        detail: "The requested collection was not found.");

    private ConflictObjectResult DuplicateMembershipConflict() => Conflict(new ProblemDetails
    {
        Status = StatusCodes.Status409Conflict,
        Title = "Tool already in collection",
        Detail = "This AI tool is already a member of the collection.",
    });

    private static bool IsUniqueConstraintCollision(DbUpdateException exception, string constraintName)
    {
        if (exception.InnerException is SqlException sqlException &&
            (sqlException.Number == 2601 || sqlException.Number == 2627))
        {
            return sqlException.Message.Contains(constraintName, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }
}
