using System.IdentityModel.Tokens.Jwt;
using AICompass.Api.Contracts;
using AICompass.Api.Data;
using AICompass.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AICompass.Api.Controllers;

[ApiController]
[Route("api/preferences")]
[Authorize]
public sealed class PreferencesController(
    AICompassDbContext dbContext,
    TimeProvider timeProvider) : ControllerBase
{
    private const int MaxPreferenceIds = 100;
    [HttpGet]
    [ProducesResponseType<UserPreferencesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserPreferencesResponse>> Get(CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null) return Unauthorized();

        var response = await BuildPreferencesResponseAsync(userId, cancellationToken);
        return Ok(response);
    }

    [HttpPut]
    [ProducesResponseType<UserPreferencesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserPreferencesResponse>> Update(
        UpdatePreferencesRequest request,
        CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null) return Unauthorized();

        if (request.CategoryIds is null)
        {
            ModelState.AddModelError(nameof(request.CategoryIds), "CategoryIds list is required.");
        }
        else if (request.CategoryIds.Count > MaxPreferenceIds)
        {
            ModelState.AddModelError(nameof(request.CategoryIds), $"Cannot select more than {MaxPreferenceIds} categories.");
        }
        else if (request.CategoryIds.Any(id => id <= 0))
        {
            ModelState.AddModelError(nameof(request.CategoryIds), "CategoryIds must contain only positive identifiers.");
        }

        if (request.UseCaseIds is null)
        {
            ModelState.AddModelError(nameof(request.UseCaseIds), "UseCaseIds list is required.");
        }
        else if (request.UseCaseIds.Count > MaxPreferenceIds)
        {
            ModelState.AddModelError(nameof(request.UseCaseIds), $"Cannot select more than {MaxPreferenceIds} use cases.");
        }
        else if (request.UseCaseIds.Any(id => id <= 0))
        {
            ModelState.AddModelError(nameof(request.UseCaseIds), "UseCaseIds must contain only positive identifiers.");
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var categoryIds = request.CategoryIds!.Distinct().ToList();
        var useCaseIds = request.UseCaseIds!.Distinct().ToList();

        if (categoryIds.Count == 0 && useCaseIds.Count == 0)
        {
            ModelState.AddModelError(
                nameof(request.CategoryIds),
                "Select at least one category or use-case interest.");
            return ValidationProblem(ModelState);
        }

        if (categoryIds.Count > 0)
        {
            var validCategoryIds = await dbContext.Categories
                .AsNoTracking()
                .Where(c => categoryIds.Contains(c.Id) && c.IsActive)
                .Select(c => c.Id)
                .ToListAsync(cancellationToken);

            if (validCategoryIds.Count != categoryIds.Count)
            {
                ModelState.AddModelError(
                    nameof(request.CategoryIds),
                    "One or more selected categories do not exist or are inactive.");
                return ValidationProblem(ModelState);
            }
        }

        if (useCaseIds.Count > 0)
        {
            var validUseCaseIds = await dbContext.UseCases
                .AsNoTracking()
                .Where(u => useCaseIds.Contains(u.Id))
                .Select(u => u.Id)
                .ToListAsync(cancellationToken);

            if (validUseCaseIds.Count != useCaseIds.Count)
            {
                ModelState.AddModelError(
                    nameof(request.UseCaseIds),
                    "One or more selected use cases do not exist.");
                return ValidationProblem(ModelState);
            }
        }

        var now = timeProvider.GetUtcNow();
        var pref = await dbContext.UserPreferences
            .SingleOrDefaultAsync(p => p.UserId == userId, cancellationToken);

        if (pref is null)
        {
            pref = new UserPreference
            {
                UserId = userId,
                OnboardingCompleted = true,
                OnboardingSkipped = false,
                BrowsingHistoryEnabled = request.BrowsingHistoryEnabled ?? false,
                CreatedAt = now,
                UpdatedAt = now,
            };
            dbContext.UserPreferences.Add(pref);
        }
        else
        {
            pref.OnboardingCompleted = true;
            pref.OnboardingSkipped = false;
            if (request.BrowsingHistoryEnabled is bool enabled)
            {
                pref.BrowsingHistoryEnabled = enabled;
            }
            pref.UpdatedAt = now;
        }

        var existingCategories = await dbContext.UserCategoryPreferences
            .Where(c => c.UserId == userId)
            .ToListAsync(cancellationToken);

        var existingCatSet = existingCategories.Select(c => c.CategoryId).ToHashSet();
        var targetCatSet = categoryIds.ToHashSet();

        dbContext.UserCategoryPreferences.RemoveRange(
            existingCategories.Where(c => !targetCatSet.Contains(c.CategoryId)));

        foreach (var catId in categoryIds.Where(id => !existingCatSet.Contains(id)))
        {
            dbContext.UserCategoryPreferences.Add(new UserCategoryPreference
            {
                UserId = userId,
                CategoryId = catId,
                CreatedAt = now,
            });
        }

        var existingUseCases = await dbContext.UserUseCasePreferences
            .Where(u => u.UserId == userId)
            .ToListAsync(cancellationToken);

        var existingUseCaseSet = existingUseCases.Select(u => u.UseCaseId).ToHashSet();
        var targetUseCaseSet = useCaseIds.ToHashSet();

        dbContext.UserUseCasePreferences.RemoveRange(
            existingUseCases.Where(u => !targetUseCaseSet.Contains(u.UseCaseId)));

        foreach (var ucId in useCaseIds.Where(id => !existingUseCaseSet.Contains(id)))
        {
            dbContext.UserUseCasePreferences.Add(new UserUseCasePreference
            {
                UserId = userId,
                UseCaseId = ucId,
                CreatedAt = now,
            });
        }

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUserPreferencesUniqueCollision(exception))
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Preferences update conflict",
                Detail = "Preferences were updated concurrently. Please retry.",
            });
        }

        var response = await BuildPreferencesResponseAsync(userId, cancellationToken);
        return Ok(response);
    }

    [HttpPost("skip-onboarding")]
    [ProducesResponseType<UserPreferencesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserPreferencesResponse>> SkipOnboarding(CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null) return Unauthorized();

        var now = timeProvider.GetUtcNow();
        var pref = await dbContext.UserPreferences
            .SingleOrDefaultAsync(p => p.UserId == userId, cancellationToken);

        if (pref is null)
        {
            pref = new UserPreference
            {
                UserId = userId,
                OnboardingCompleted = false,
                OnboardingSkipped = true,
                BrowsingHistoryEnabled = false,
                CreatedAt = now,
                UpdatedAt = now,
            };
            dbContext.UserPreferences.Add(pref);
        }
        else if (!pref.OnboardingCompleted)
        {
            pref.OnboardingSkipped = true;
            pref.UpdatedAt = now;
        }

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUserPreferencesUniqueCollision(exception))
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Preferences update conflict",
                Detail = "Preferences were updated concurrently. Please retry.",
            });
        }

        var response = await BuildPreferencesResponseAsync(userId, cancellationToken);
        return Ok(response);
    }

    [HttpPut("browsing-history")]
    [ProducesResponseType<UserPreferencesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserPreferencesResponse>> UpdateBrowsingHistorySetting(
        UpdateBrowsingHistorySettingRequest request,
        CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null) return Unauthorized();

        var now = timeProvider.GetUtcNow();
        var pref = await dbContext.UserPreferences
            .SingleOrDefaultAsync(p => p.UserId == userId, cancellationToken);

        if (pref is null)
        {
            pref = new UserPreference
            {
                UserId = userId,
                OnboardingCompleted = false,
                OnboardingSkipped = false,
                BrowsingHistoryEnabled = request.Enabled,
                CreatedAt = now,
                UpdatedAt = now,
            };
            dbContext.UserPreferences.Add(pref);
        }
        else
        {
            pref.BrowsingHistoryEnabled = request.Enabled;
            pref.UpdatedAt = now;
        }

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUserPreferencesUniqueCollision(exception))
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Preferences update conflict",
                Detail = "Preferences were updated concurrently. Please retry.",
            });
        }

        var response = await BuildPreferencesResponseAsync(userId, cancellationToken);
        return Ok(response);
    }

    [HttpDelete("browsing-history")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ClearBrowsingHistory(CancellationToken cancellationToken)
    {
        var userId = GetAuthenticatedUserId();
        if (userId is null) return Unauthorized();

        await dbContext.UserBrowsingHistory
            .Where(h => h.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);

        return NoContent();
    }

    private static bool IsUserPreferencesUniqueCollision(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 } sqlException &&
        sqlException.Message.Contains("UX_UserPreferences_UserId", StringComparison.OrdinalIgnoreCase);

    private string? GetAuthenticatedUserId()
    {
        var userId = User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
        return string.IsNullOrWhiteSpace(userId) ? null : userId;
    }

    private async Task<UserPreferencesResponse> BuildPreferencesResponseAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        var pref = await dbContext.UserPreferences
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.UserId == userId, cancellationToken);

        var categoryIds = await dbContext.UserCategoryPreferences
            .AsNoTracking()
            .Where(c => c.UserId == userId && c.Category.IsActive)
            .OrderBy(c => c.CategoryId)
            .Select(c => c.CategoryId)
            .ToListAsync(cancellationToken);

        var useCaseIds = await dbContext.UserUseCasePreferences
            .AsNoTracking()
            .Where(u => u.UserId == userId)
            .OrderBy(u => u.UseCaseId)
            .Select(u => u.UseCaseId)
            .ToListAsync(cancellationToken);

        return new UserPreferencesResponse(
            pref?.OnboardingCompleted ?? false,
            pref?.OnboardingSkipped ?? false,
            categoryIds.Count > 0 || useCaseIds.Count > 0,
            pref?.BrowsingHistoryEnabled ?? false,
            categoryIds,
            useCaseIds,
            pref?.UpdatedAt);
    }
}
