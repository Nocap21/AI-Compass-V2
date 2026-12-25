using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AICompass.Api.Authorization;
using AICompass.Api.Contracts;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class Part2SecurityIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task ForwardedHeaders_IgnoresUntrustedProxyHeaders_WhenProxyNotInKnownProxies()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        using var factory = new IntegrationTestApplicationFactory(
            fixture.Database,
            new Dictionary<string, string?>
            {
                ["ForwardedHeaders:Enabled"] = "true",
                ["ForwardedHeaders:KnownProxies:0"] = "203.0.113.250",
                ["RateLimiting:ToolMatchPermitLimit"] = "2",
            });
        factory.StartHostWithIsolatedConfiguration();

        using var client = new HttpClient(factory.Server.CreateHandler(), disposeHandler: true)
        {
            BaseAddress = new Uri("https://localhost"),
        };

        for (var i = 0; i < 2; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/tools/match")
            {
                Content = JsonContent.Create(new { Query = "writing docs" }),
            };
            req.Headers.Add("X-Forwarded-For", $"198.51.100.{i + 10}");
            using var res = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        }

        // Different X-Forwarded-For from an untrusted source must still hit the 3rd-request rate limit.
        using var throttledReq = new HttpRequestMessage(HttpMethod.Post, "/api/tools/match")
        {
            Content = JsonContent.Create(new { Query = "writing docs" }),
        };
        throttledReq.Headers.Add("X-Forwarded-For", "198.51.100.99");
        using var throttledRes = await client.SendAsync(throttledReq);
        Assert.Equal(HttpStatusCode.TooManyRequests, throttledRes.StatusCode);
    }

    [Fact]
    public async Task Cors_SupportsNonAuthEndpointsAndPutDeletePreflight()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        using var client = helpers.CreateStatelessHttpsClient();

        using var deletePreflight = new HttpRequestMessage(HttpMethod.Options, "/api/bookmarks/chatgpt");
        deletePreflight.Headers.Add("Origin", IntegrationTestApplicationFactory.AllowedOrigin);
        deletePreflight.Headers.Add("Access-Control-Request-Method", "DELETE");
        deletePreflight.Headers.Add("Access-Control-Request-Headers", "Authorization");
        using var deleteResp = await client.SendAsync(deletePreflight);
        Assert.Equal(HttpStatusCode.NoContent, deleteResp.StatusCode);
        Assert.Equal(IntegrationTestApplicationFactory.AllowedOrigin, deleteResp.Headers.GetValues("Access-Control-Allow-Origin").Single());

        using var putPreflight = new HttpRequestMessage(HttpMethod.Options, "/api/collections/1");
        putPreflight.Headers.Add("Origin", IntegrationTestApplicationFactory.AllowedOrigin);
        putPreflight.Headers.Add("Access-Control-Request-Method", "PUT");
        putPreflight.Headers.Add("Access-Control-Request-Headers", "Authorization, Content-Type");
        using var putResp = await client.SendAsync(putPreflight);
        Assert.Equal(HttpStatusCode.NoContent, putResp.StatusCode);
        Assert.Equal(IntegrationTestApplicationFactory.AllowedOrigin, putResp.Headers.GetValues("Access-Control-Allow-Origin").Single());

        using var toolsReq = new HttpRequestMessage(HttpMethod.Get, "/api/tools");
        toolsReq.Headers.Add("Origin", IntegrationTestApplicationFactory.AllowedOrigin);
        using var toolsResp = await client.SendAsync(toolsReq);
        Assert.Equal(HttpStatusCode.OK, toolsResp.StatusCode);
        Assert.Equal(IntegrationTestApplicationFactory.AllowedOrigin, toolsResp.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task RateLimiting_ConfirmEmail_Registration_And_ResendConfirmation_Return429()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        using var factory = new IntegrationTestApplicationFactory(
            fixture.Database,
            new Dictionary<string, string?>
            {
                ["RateLimiting:ConfirmEmailPermitLimit"] = "2",
                ["RateLimiting:RegistrationPermitLimit"] = "2",
            });
        factory.StartHostWithIsolatedConfiguration();

        using var client = new HttpClient(factory.Server.CreateHandler(), disposeHandler: true)
        {
            BaseAddress = new Uri("https://localhost"),
        };

        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.BadRequest,
                (await client.PostAsJsonAsync("/api/auth/confirm-email", new { UserId = "u", Token = "t" })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await client.PostAsJsonAsync("/api/auth/confirm-email", new { UserId = "u", Token = "t" })).StatusCode);

        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.Accepted,
                (await client.PostAsJsonAsync("/api/auth/resend-confirmation", new { Email = $"missing-{i}@example.test" })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await client.PostAsJsonAsync("/api/auth/resend-confirmation", new { Email = "missing-3@example.test" })).StatusCode);

        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.Accepted,
                (await client.PostAsJsonAsync("/api/auth/register", new
                {
                    FullName = "Rate Test",
                    Email = $"ratetest-{Guid.NewGuid():N}@integration.test",
                    Password = IntegrationTestHelpers.CreateValidPassword(),
                })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await client.PostAsJsonAsync("/api/auth/register", new
            {
                FullName = "Rate Test",
                Email = $"ratetest-{Guid.NewGuid():N}@integration.test",
                Password = IntegrationTestHelpers.CreateValidPassword(),
            })).StatusCode);
    }

    [Fact]
    public async Task ForgotAndResetPassword_EnforceUniform202_TokenOneTimeUse_AndSessionRevocation()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        using var client = helpers.CreateHttpsCookieClient();

        // 1. Nonexistent account -> 202 Accepted, no email enqueued.
        using var unknownResp = await client.PostAsJsonAsync("/api/auth/forgot-password", new { Email = $"none-{Guid.NewGuid():N}@integration.test" });
        Assert.Equal(HttpStatusCode.Accepted, unknownResp.StatusCode);

        // 2. Unconfirmed account -> 202 Accepted, no PasswordReset email enqueued.
        var unconfirmedEmail = $"unconfirmed-{Guid.NewGuid():N}@integration.test";
        await client.PostAsJsonAsync("/api/auth/register", new
        {
            FullName = "Unconfirmed User",
            Email = unconfirmedEmail,
            Password = IntegrationTestHelpers.CreateValidPassword(),
        });
        using var unconfirmedResp = await client.PostAsJsonAsync("/api/auth/forgot-password", new { Email = unconfirmedEmail });
        Assert.Equal(HttpStatusCode.Accepted, unconfirmedResp.StatusCode);

        // 3. Confirmed account -> login first to create an active refresh family, then request reset.
        var oldPassword = IntegrationTestHelpers.CreateValidPassword();
        var confirmed = await helpers.CreateUserWithPasswordAsync(oldPassword, ApplicationRoles.User);

        using var loginReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { Email = confirmed.Email!, Password = oldPassword }),
        };
        using var loginResp = await client.SendAsync(loginReq);
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);

        using var forgotResp = await client.PostAsJsonAsync("/api/auth/forgot-password", new { Email = confirmed.Email! });
        Assert.Equal(HttpStatusCode.Accepted, forgotResp.StatusCode);

        var sent = await fixture.Factory.EmailSender.WaitForMessageAsync(confirmed.Email!, TimeSpan.FromSeconds(10));
        var linkLine = sent.TextBody.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .First(line => line.Contains("/reset-password#userId=", StringComparison.Ordinal));
        var fragment = new Uri(linkLine.Trim()).Fragment.TrimStart('#');
        var pairs = fragment.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .ToDictionary(parts => parts[0], parts => Uri.UnescapeDataString(parts[1]));
        var userId = pairs["userId"];
        var token = pairs["token"];

        // 4. Invalid token -> 400
        using var badTokenResp = await client.PostAsJsonAsync("/api/auth/reset-password", new
        {
            UserId = userId,
            Token = "invalid-token",
            NewPassword = IntegrationTestHelpers.CreateValidPassword(),
        });
        Assert.Equal(HttpStatusCode.BadRequest, badTokenResp.StatusCode);

        // 5. Weak password -> 400
        using var weakPwdResp = await client.PostAsJsonAsync("/api/auth/reset-password", new
        {
            UserId = userId,
            Token = token,
            NewPassword = "short",
        });
        Assert.Equal(HttpStatusCode.BadRequest, weakPwdResp.StatusCode);

        // 6. Valid reset -> 200 OK, active refresh tokens revoked, old password fails, new password works, token cannot be reused.
        var newPassword = IntegrationTestHelpers.CreateValidPassword() + "!9Z";
        using var resetResp = await client.PostAsJsonAsync("/api/auth/reset-password", new
        {
            UserId = userId,
            Token = token,
            NewPassword = newPassword,
        });
        Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);

        var tokensAfterReset = await helpers.GetRefreshTokenSnapshotsAsync(confirmed.Id);
        Assert.NotEmpty(tokensAfterReset);
        Assert.All(tokensAfterReset, t => Assert.NotNull(t.RevokedAt));

        using var reuseResp = await client.PostAsJsonAsync("/api/auth/reset-password", new
        {
            UserId = userId,
            Token = token,
            NewPassword = IntegrationTestHelpers.CreateValidPassword() + "!8Y",
        });
        Assert.Equal(HttpStatusCode.BadRequest, reuseResp.StatusCode);

        using var oldLoginResp = await client.PostAsJsonAsync("/api/auth/login", new { Email = confirmed.Email!, Password = oldPassword });
        Assert.Equal(HttpStatusCode.Unauthorized, oldLoginResp.StatusCode);

        using var newLoginResp = await client.PostAsJsonAsync("/api/auth/login", new { Email = confirmed.Email!, Password = newPassword });
        Assert.Equal(HttpStatusCode.OK, newLoginResp.StatusCode);
    }

    [Fact]
    public async Task LogoutAll_RequiresAuth_RevokesOnlyCallerSessions_AndIsIdempotent()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        using var anonClient = helpers.CreateStatelessHttpsClient();
        using var anonResp = await anonClient.PostAsync("/api/auth/logout-all", null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonResp.StatusCode);

        var pwdA = IntegrationTestHelpers.CreateValidPassword();
        var userA = await helpers.CreateUserWithPasswordAsync(pwdA, ApplicationRoles.User);
        var pwdB = IntegrationTestHelpers.CreateValidPassword();
        var userB = await helpers.CreateUserWithPasswordAsync(pwdB, ApplicationRoles.User);

        using var clientA = helpers.CreateHttpsCookieClient();
        using var loginA = await clientA.PostAsJsonAsync("/api/auth/login", new { Email = userA.Email!, Password = pwdA });
        Assert.Equal(HttpStatusCode.OK, loginA.StatusCode);
        var loginBodyA = await loginA.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(loginBodyA);

        using var clientB = helpers.CreateHttpsCookieClient();
        using var loginB = await clientB.PostAsJsonAsync("/api/auth/login", new { Email = userB.Email!, Password = pwdB });
        Assert.Equal(HttpStatusCode.OK, loginB.StatusCode);

        clientA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", loginBodyA.AccessToken);
        using var logoutAll1 = await clientA.PostAsync("/api/auth/logout-all", null);
        Assert.Equal(HttpStatusCode.NoContent, logoutAll1.StatusCode);

        // Repeated call remains idempotent 204.
        using var logoutAll2 = await clientA.PostAsync("/api/auth/logout-all", null);
        Assert.Equal(HttpStatusCode.NoContent, logoutAll2.StatusCode);

        var tokensA = await helpers.GetRefreshTokenSnapshotsAsync(userA.Id);
        Assert.NotEmpty(tokensA);
        Assert.All(tokensA, t => Assert.NotNull(t.RevokedAt));

        // User B's refresh session remains active.
        var tokensB = await helpers.GetRefreshTokenSnapshotsAsync(userB.Id);
        Assert.NotEmpty(tokensB);
        Assert.Contains(tokensB, t => t.RevokedAt is null);
    }

    [Fact]
    public async Task AdminController_RejectsNonAdminUserWith403()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var user = await helpers.CreateUserAsync(ApplicationRoles.User);
        var token = fixture.Factory!.CreateAccessTokenForTests(
            user,
            DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddMinutes(5),
            roles: [ApplicationRoles.User]);

        using var client = helpers.CreateStatelessHttpsClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/categories")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/admin/tools", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/admin/tools/1/publication/publish", null)).StatusCode);
    }

    [Fact]
    public async Task PreferencesAndRecommendations_IsolateUsers()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var category = new Category { Name = $"IsoCat-{Guid.NewGuid():N}", Slug = $"iso-cat-{Guid.NewGuid():N}", IsActive = true };
        var tool = new AiTool
        {
            Name = $"IsoTool-{Guid.NewGuid():N}",
            Slug = $"iso-tool-{Guid.NewGuid():N}",
            ShortDescription = "Isolation test tool.",
            OfficialUrl = "https://example.test/iso",
            VerificationStatus = VerificationStatus.Verified,
            ApprovalStatus = ApprovalStatus.Approved,
            IsPublished = true,
            PublishedAt = DateTimeOffset.UtcNow,
        };
        await using (var scope = fixture.Factory!.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            db.Categories.Add(category);
            await db.SaveChangesAsync();
            tool.CategoryId = category.Id;
            db.AiTools.Add(tool);
            await db.SaveChangesAsync();
        }

        var userA = await helpers.CreateUserAsync(ApplicationRoles.User);
        var tokenA = fixture.Factory.CreateAccessTokenForTests(userA, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);
        var userB = await helpers.CreateUserAsync(ApplicationRoles.User);
        var tokenB = fixture.Factory.CreateAccessTokenForTests(userB, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);

        using var clientA = helpers.CreateStatelessHttpsClient();
        clientA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        using var clientB = helpers.CreateStatelessHttpsClient();
        clientB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);

        Assert.Equal(HttpStatusCode.OK, (await clientA.PutAsJsonAsync("/api/preferences", new
        {
            CategoryIds = new[] { category.Id },
            UseCaseIds = Array.Empty<int>(),
            BrowsingHistoryEnabled = true,
        })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await clientA.PostAsync($"/api/recommendations/history/{tool.Slug}", null)).StatusCode);

        // User B must see unconfigured preferences and empty recommendations, and deleting B's history must not touch A.
        Assert.Equal(HttpStatusCode.NoContent, (await clientB.DeleteAsync("/api/preferences/browsing-history")).StatusCode);
        var prefsB = await (await clientB.GetAsync("/api/preferences")).Content.ReadFromJsonAsync<UserPreferencesResponse>();
        Assert.NotNull(prefsB);
        Assert.False(prefsB.HasConfiguredInterests);
        Assert.Empty(prefsB.CategoryIds);

        var recsB = await (await clientB.GetAsync("/api/recommendations")).Content.ReadFromJsonAsync<RecommendationsResponse>();
        Assert.NotNull(recsB);
        Assert.False(recsB.Configured);
        Assert.Empty(recsB.Items);

        var prefsA = await (await clientA.GetAsync("/api/preferences")).Content.ReadFromJsonAsync<UserPreferencesResponse>();
        Assert.NotNull(prefsA);
        Assert.True(prefsA.HasConfiguredInterests);
        Assert.Contains(category.Id, prefsA.CategoryIds);
    }
}
