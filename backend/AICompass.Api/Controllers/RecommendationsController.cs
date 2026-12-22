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
[Route("api/recommendations")]
[Authorize]
public sealed class RecommendationsController(
    AICompassDbContext dbContext,
    TimeProvider timeProvider) : ControllerBase
{
    private const int MaxRecommendations = 3;
    private const int CategoryMatchWeight = 10;
    private const int UseCaseMatchWeight = 8;
    private const int HistoryDirectViewWeight = 2;
    private const int HistoryCategoryAffinityWeight = 3;
    private const int HistoryUseCaseAffinityWeight = 2;

    [HttpGet]
    [ProducesResponseType<RecommendationsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<RecommendationsResponse>> Get(CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null) return Unauthorized();

        var categoryIds = (await dbContext.UserCategoryPreferences
            .AsNoTracking()
            .Where(c => c.UserId == userId && c.Category.IsActive)
            .Select(c => c.CategoryId)
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var useCaseIds = (await dbContext.UserUseCasePreferences
            .AsNoTracking()
            .Where(u => u.UserId == userId)
            .Select(u => u.UseCaseId)
            .ToListAsync(cancellationToken))
            .ToHashSet();

        if (categoryIds.Count == 0 && useCaseIds.Count == 0)
        {
            return Ok(new RecommendationsResponse(false, []));
        }

        var browsingHistoryEnabled = await dbContext.UserPreferences
            .AsNoTracking()
            .Where(p => p.UserId == userId)
            .Select(p => p.BrowsingHistoryEnabled)
            .SingleOrDefaultAsync(cancellationToken);

        var viewedToolIds = new HashSet<int>();
        var historyCategoryIds = new HashSet<int>();
        var historyUseCaseIds = new HashSet<int>();

        if (browsingHistoryEnabled)
        {
            var history = await dbContext.UserBrowsingHistory
                .AsNoTracking()
                .Where(h =>
                    h.UserId == userId &&
                    h.AiTool.VerificationStatus == VerificationStatus.Verified &&
                    h.AiTool.ApprovalStatus == ApprovalStatus.Approved &&
                    h.AiTool.IsPublished)
                .OrderByDescending(h => h.ViewedAt)
                .Take(20)
                .Select(h => new
                {
                    h.AiToolId,
                    CategoryId = h.AiTool.Category != null && h.AiTool.Category.IsActive
                        ? h.AiTool.CategoryId
                        : null,
                    UseCaseIds = h.AiTool.ToolUseCases.Select(tu => tu.UseCaseId).ToList(),
                })
                .ToListAsync(cancellationToken);

            foreach (var entry in history)
            {
                viewedToolIds.Add(entry.AiToolId);
                if (entry.CategoryId is int catId) historyCategoryIds.Add(catId);
                foreach (var ucId in entry.UseCaseIds) historyUseCaseIds.Add(ucId);
            }
        }

        // Only query published, verified, approved tools that match at least one primary interest.
        var candidates = await dbContext.AiTools
            .AsNoTracking()
            .Where(tool =>
                tool.VerificationStatus == VerificationStatus.Verified &&
                tool.ApprovalStatus == ApprovalStatus.Approved &&
                tool.IsPublished &&
                ((tool.CategoryId != null &&
                  tool.Category != null &&
                  tool.Category.IsActive &&
                  categoryIds.Contains(tool.CategoryId.Value)) ||
                 tool.ToolUseCases.Any(tu => useCaseIds.Contains(tu.UseCaseId))))
            .Select(tool => new
            {
                tool.Id,
                tool.Name,
                tool.Slug,
                tool.ShortDescription,
                tool.OfficialUrl,
                tool.LogoUrl,
                tool.CreatedAt,
                Category = tool.Category != null && tool.Category.IsActive
                    ? new PublicCategoryDto(
                        tool.Category.Id,
                        tool.Category.Name,
                        tool.Category.Slug,
                        tool.Category.Description)
                    : null,
                UseCaseIds = tool.ToolUseCases.Select(tu => tu.UseCaseId).ToList(),
            })
            .ToListAsync(cancellationToken);

        var ranked = candidates
            .Select(tool =>
            {
                var score = 0;

                if (tool.Category is not null && categoryIds.Contains(tool.Category.Id))
                {
                    score += CategoryMatchWeight;
                }

                var matchedUseCases = tool.UseCaseIds.Count(ucId => useCaseIds.Contains(ucId));
                score += matchedUseCases * UseCaseMatchWeight;

                if (browsingHistoryEnabled)
                {
                    if (viewedToolIds.Contains(tool.Id))
                    {
                        score += HistoryDirectViewWeight;
                    }

                    if (tool.Category is not null && historyCategoryIds.Contains(tool.Category.Id))
                    {
                        score += HistoryCategoryAffinityWeight;
                    }

                    if (tool.UseCaseIds.Any(ucId => historyUseCaseIds.Contains(ucId)))
                    {
                        score += HistoryUseCaseAffinityWeight;
                    }
                }

                return new
                {
                    Tool = tool,
                    Score = score,
                };
            })
            .Where(entry => entry.Score > 0)
            .OrderByDescending(entry => entry.Score)
            .ThenByDescending(entry => entry.Tool.CreatedAt)
            .ThenBy(entry => entry.Tool.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxRecommendations)
            .Select(entry => new RecommendationItemDto(
                entry.Tool.Id,
                entry.Tool.Name,
                entry.Tool.Slug,
                entry.Tool.ShortDescription,
                entry.Tool.OfficialUrl,
                entry.Tool.LogoUrl,
                entry.Tool.Category,
                entry.Score))
            .ToList();

        return Ok(new RecommendationsResponse(true, ranked));
    }

    [HttpPost("history/{toolSlug}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> RecordView(
        string toolSlug,
        CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null) return Unauthorized();

        var browsingHistoryEnabled = await dbContext.UserPreferences
            .AsNoTracking()
            .Where(p => p.UserId == userId)
            .Select(p => p.BrowsingHistoryEnabled)
            .SingleOrDefaultAsync(cancellationToken);

        // Do not collect browsing history while the feature is disabled.
        if (!browsingHistoryEnabled)
        {
            return NoContent();
        }

        var normalizedSlug = toolSlug.Trim();
        var toolId = await dbContext.AiTools
            .AsNoTracking()
            .Where(tool =>
                tool.Slug == normalizedSlug &&
                tool.VerificationStatus == VerificationStatus.Verified &&
                tool.ApprovalStatus == ApprovalStatus.Approved &&
                tool.IsPublished)
            .Select(tool => (int?)tool.Id)
            .SingleOrDefaultAsync(cancellationToken);

        if (toolId is null)
        {
            return NoContent();
        }

        var now = timeProvider.GetUtcNow();
        var existing = await dbContext.UserBrowsingHistory
            .SingleOrDefaultAsync(
                h => h.UserId == userId && h.AiToolId == toolId.Value,
                cancellationToken);

        if (existing is not null)
        {
            existing.ViewedAt = now;
            await dbContext.SaveChangesAsync(cancellationToken);
            return NoContent();
        }

        dbContext.UserBrowsingHistory.Add(new UserBrowsingHistory
        {
            UserId = userId,
            AiToolId = toolId.Value,
            ViewedAt = now,
        });

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintCollision(exception, "UX_UserBrowsingHistory_UserId_AiToolId"))
        {
            // Concurrent view insert is idempotent.
        }

        return NoContent();
    }

    private string? GetAuthenticatedUserId()
    {
        var userId = User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
        return string.IsNullOrWhiteSpace(userId) ? null : userId;
    }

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
