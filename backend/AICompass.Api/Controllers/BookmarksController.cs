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
[Route("api/bookmarks")]
[Authorize]
public sealed class BookmarksController(
    AICompassDbContext dbContext,
    TimeProvider timeProvider,
    ILogger<BookmarksController> logger) : ControllerBase
{
    private const int MaxImportBatchSize = 200;

    [HttpGet]
    [ProducesResponseType<IReadOnlyList<BookmarkItemDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<BookmarkItemDto>>> GetAll(CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var items = await GetUserBookmarkDtosAsync(userId, cancellationToken);
        return Ok(items);
    }

    [HttpGet("{toolSlug}")]
    [ProducesResponseType<BookmarkStatusResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<BookmarkStatusResponse>> GetStatus(
        string toolSlug,
        CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var normalizedSlug = toolSlug.Trim();
        var tool = await GetPublicTools()
            .Where(item => item.Slug == normalizedSlug)
            .Select(item => new { item.Id, item.Slug })
            .SingleOrDefaultAsync(cancellationToken);

        if (tool is null)
        {
            return ToolNotFound();
        }

        var existing = await dbContext.Bookmarks
            .AsNoTracking()
            .Where(bookmark => bookmark.UserId == userId && bookmark.AiToolId == tool.Id)
            .Select(bookmark => new { bookmark.CreatedAt })
            .SingleOrDefaultAsync(cancellationToken);

        return Ok(new BookmarkStatusResponse(
            tool.Slug,
            existing is not null,
            existing?.CreatedAt));
    }

    [HttpPost("{toolSlug}")]
    [ProducesResponseType<BookmarkItemDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<BookmarkItemDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<BookmarkItemDto>> Add(
        string toolSlug,
        CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null)
        {
            return Unauthorized();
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
            return ToolNotFound();
        }

        var existing = await dbContext.Bookmarks
            .AsNoTracking()
            .Where(bookmark => bookmark.UserId == userId && bookmark.AiToolId == tool.Id)
            .Select(bookmark => new { bookmark.CreatedAt })
            .SingleOrDefaultAsync(cancellationToken);

        if (existing is not null)
        {
            return Ok(new BookmarkItemDto(
                tool.Id,
                tool.Name,
                tool.Slug,
                tool.ShortDescription,
                tool.OfficialUrl,
                tool.LogoUrl,
                tool.Category,
                tool.CreatedAt,
                existing.CreatedAt));
        }

        var now = timeProvider.GetUtcNow();
        var bookmark = new Bookmark
        {
            UserId = userId,
            AiToolId = tool.Id,
            CreatedAt = now,
        };

        dbContext.Bookmarks.Add(bookmark);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintCollision(exception, "UX_Bookmarks_UserId_AiToolId"))
        {
            logger.LogInformation("Concurrent duplicate bookmark insert handled idempotently for tool {ToolSlug}.", tool.Slug);
            dbContext.Entry(bookmark).State = EntityState.Detached;

            var persisted = await dbContext.Bookmarks
                .AsNoTracking()
                .Where(item => item.UserId == userId && item.AiToolId == tool.Id)
                .Select(item => new { item.CreatedAt })
                .SingleOrDefaultAsync(cancellationToken);

            return Ok(new BookmarkItemDto(
                tool.Id,
                tool.Name,
                tool.Slug,
                tool.ShortDescription,
                tool.OfficialUrl,
                tool.LogoUrl,
                tool.Category,
                tool.CreatedAt,
                persisted?.CreatedAt ?? now));
        }

        var dto = new BookmarkItemDto(
            tool.Id,
            tool.Name,
            tool.Slug,
            tool.ShortDescription,
            tool.OfficialUrl,
            tool.LogoUrl,
            tool.Category,
            tool.CreatedAt,
            bookmark.CreatedAt);

        return CreatedAtAction(nameof(GetStatus), new { toolSlug = tool.Slug }, dto);
    }

    [HttpDelete("{toolSlug}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Remove(
        string toolSlug,
        CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var normalizedSlug = toolSlug.Trim();
        var bookmark = await dbContext.Bookmarks
            .SingleOrDefaultAsync(
                item => item.UserId == userId && item.AiTool.Slug == normalizedSlug,
                cancellationToken);

        if (bookmark is null)
        {
            return Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Bookmark not found",
                detail: "The requested bookmark was not found.");
        }

        dbContext.Bookmarks.Remove(bookmark);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Bookmark not found",
                detail: "The requested bookmark was not found.");
        }

        return NoContent();
    }

    [HttpPost("import")]
    [ProducesResponseType<BookmarkImportResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<BookmarkImportResponse>> Import(
        BookmarkImportRequest request,
        CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        if (request.Slugs is null)
        {
            ModelState.AddModelError(nameof(request.Slugs), "Slugs list is required.");
            return ValidationProblem(ModelState);
        }

        if (request.Slugs.Count > MaxImportBatchSize)
        {
            ModelState.AddModelError(
                nameof(request.Slugs),
                $"Cannot import more than {MaxImportBatchSize} bookmarks in a single request.");
            return ValidationProblem(ModelState);
        }

        var normalizedSlugs = request.Slugs
            .Where(slug => !string.IsNullOrWhiteSpace(slug))
            .Select(slug => slug.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var importedCount = 0;
        var alreadyBookmarkedCount = 0;
        var ignoredSlugs = new List<string>();

        if (normalizedSlugs.Count > 0)
        {
            var matchingTools = await GetPublicTools()
                .Where(tool => normalizedSlugs.Contains(tool.Slug))
                .Select(tool => new { tool.Id, tool.Slug })
                .ToListAsync(cancellationToken);

            var toolsBySlug = matchingTools.ToDictionary(tool => tool.Slug, tool => tool.Id, StringComparer.Ordinal);
            foreach (var slug in normalizedSlugs)
            {
                if (!toolsBySlug.ContainsKey(slug))
                {
                    ignoredSlugs.Add(slug);
                }
            }

            var matchingToolIds = matchingTools.Select(tool => tool.Id).ToList();
            if (matchingToolIds.Count > 0)
            {
                var existingToolIds = (await dbContext.Bookmarks
                    .AsNoTracking()
                    .Where(bookmark => bookmark.UserId == userId && matchingToolIds.Contains(bookmark.AiToolId))
                    .Select(bookmark => bookmark.AiToolId)
                    .ToListAsync(cancellationToken))
                    .ToHashSet();

                alreadyBookmarkedCount = existingToolIds.Count;
                var now = timeProvider.GetUtcNow();
                var newBookmarks = matchingToolIds
                    .Where(toolId => !existingToolIds.Contains(toolId))
                    .Select(toolId => new Bookmark
                    {
                        UserId = userId,
                        AiToolId = toolId,
                        CreatedAt = now,
                    })
                    .ToList();

                if (newBookmarks.Count > 0)
                {
                    dbContext.Bookmarks.AddRange(newBookmarks);
                    try
                    {
                        await dbContext.SaveChangesAsync(cancellationToken);
                        importedCount = newBookmarks.Count;
                    }
                    catch (DbUpdateException exception) when (IsUniqueConstraintCollision(exception, "UX_Bookmarks_UserId_AiToolId"))
                    {
                        logger.LogInformation("Concurrent bookmark import collision handled; falling back to per-item idempotent check.");
                        foreach (var pending in newBookmarks)
                        {
                            dbContext.Entry(pending).State = EntityState.Detached;
                        }

                        var refreshedExisting = (await dbContext.Bookmarks
                            .AsNoTracking()
                            .Where(bookmark => bookmark.UserId == userId && matchingToolIds.Contains(bookmark.AiToolId))
                            .Select(bookmark => bookmark.AiToolId)
                            .ToListAsync(cancellationToken))
                            .ToHashSet();

                        var remaining = matchingToolIds
                            .Where(toolId => !refreshedExisting.Contains(toolId))
                            .Select(toolId => new Bookmark
                            {
                                UserId = userId,
                                AiToolId = toolId,
                                CreatedAt = now,
                            })
                            .ToList();

                        if (remaining.Count > 0)
                        {
                            dbContext.Bookmarks.AddRange(remaining);
                            await dbContext.SaveChangesAsync(cancellationToken);
                        }

                        importedCount = remaining.Count;
                        alreadyBookmarkedCount = matchingToolIds.Count - importedCount;
                    }
                }
            }
        }

        var allBookmarks = await GetUserBookmarkDtosAsync(userId, cancellationToken);
        return Ok(new BookmarkImportResponse(
            importedCount,
            alreadyBookmarkedCount,
            ignoredSlugs,
            allBookmarks));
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

    private async Task<IReadOnlyList<BookmarkItemDto>> GetUserBookmarkDtosAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        return await dbContext.Bookmarks
            .AsNoTracking()
            .Where(bookmark =>
                bookmark.UserId == userId &&
                bookmark.AiTool.VerificationStatus == VerificationStatus.Verified &&
                bookmark.AiTool.ApprovalStatus == ApprovalStatus.Approved &&
                bookmark.AiTool.IsPublished)
            .OrderByDescending(bookmark => bookmark.CreatedAt)
            .ThenBy(bookmark => bookmark.Id)
            .Select(bookmark => new BookmarkItemDto(
                bookmark.AiTool.Id,
                bookmark.AiTool.Name,
                bookmark.AiTool.Slug,
                bookmark.AiTool.ShortDescription,
                bookmark.AiTool.OfficialUrl,
                bookmark.AiTool.LogoUrl,
                bookmark.AiTool.Category != null && bookmark.AiTool.Category.IsActive
                    ? new PublicCategoryDto(
                        bookmark.AiTool.Category.Id,
                        bookmark.AiTool.Category.Name,
                        bookmark.AiTool.Category.Slug,
                        bookmark.AiTool.Category.Description)
                    : null,
                bookmark.AiTool.CreatedAt,
                bookmark.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    private ObjectResult ToolNotFound() => Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "AI tool not found",
        detail: "The requested public AI tool was not found.");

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
