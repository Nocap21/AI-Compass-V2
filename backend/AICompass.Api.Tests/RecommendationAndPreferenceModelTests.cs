using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using AICompass.Api.Contracts;
using AICompass.Api.Controllers;
using AICompass.Api.Data;
using AICompass.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AICompass.Api.Tests;

public sealed class RecommendationAndPreferenceModelTests
{
    [Fact]
    public void UserPreference_DefaultsBrowsingHistoryOffAndUtcTimestamps()
    {
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);
        var pref = new UserPreference();
        var history = new UserBrowsingHistory();
        var after = DateTimeOffset.UtcNow.AddSeconds(1);

        Assert.False(pref.BrowsingHistoryEnabled);
        Assert.False(pref.OnboardingCompleted);
        Assert.False(pref.OnboardingSkipped);
        Assert.InRange(pref.CreatedAt, before, after);
        Assert.InRange(pref.UpdatedAt, before, after);
        Assert.Equal(TimeSpan.Zero, pref.CreatedAt.Offset);

        Assert.InRange(history.ViewedAt, before, after);
        Assert.Equal(TimeSpan.Zero, history.ViewedAt.Offset);
    }

    [Fact]
    public void Controllers_RequireAuthorizationAndRequestsExcludeUserId()
    {
        Assert.NotNull(typeof(PreferencesController).GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true).SingleOrDefault());
        Assert.NotNull(typeof(RecommendationsController).GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true).SingleOrDefault());

        Assert.Null(typeof(UpdatePreferencesRequest).GetProperty("UserId"));
        Assert.Null(typeof(UpdateBrowsingHistorySettingRequest).GetProperty("UserId"));
    }

    [Fact]
    public async Task PreferencesController_RejectsEmptyCategoryAndUseCaseSelections()
    {
        var options = new DbContextOptionsBuilder<AICompassDbContext>()
            .UseSqlServer("Server=.;Database=Unused;Trusted_Connection=True;")
            .Options;
        await using var dbContext = new AICompassDbContext(options);
        var controller = new PreferencesController(dbContext, TimeProvider.System)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                    [
                        new Claim(JwtRegisteredClaimNames.Sub, "user-1"),
                    ], "Bearer")),
                },
            },
        };

        var result = await controller.Update(new UpdatePreferencesRequest([], []), CancellationToken.None);
        var objectResult = Assert.IsType<ObjectResult>(result.Result);
        var problem = Assert.IsType<ValidationProblemDetails>(objectResult.Value);
        Assert.True(problem.Errors.ContainsKey("CategoryIds"));
    }
}
