using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AICompass.Api.Authorization;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class JwtAuthorizationIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task AdminAccess_RequiresAdminRoleAndReturnsOnlyAccessConfirmation()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        using (var anonymous = await client.GetAsync("/api/admin/access"))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var user = await helpers.CreateUserAsync(ApplicationRoles.User);
        var admin = await helpers.CreateUserAsync(ApplicationRoles.Admin);
        var now = DateTimeOffset.UtcNow;
        foreach (var (identity, role, expected) in new[]
                 {
                     (user, ApplicationRoles.User, HttpStatusCode.Forbidden),
                     (admin, ApplicationRoles.Admin, HttpStatusCode.OK),
                 })
        {
            var token = fixture.Factory!.CreateAccessTokenForTests(identity, now.AddMinutes(-1), now.AddMinutes(5), roles: [role]);
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/access");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request);
            Assert.Equal(expected, response.StatusCode);
            if (expected == HttpStatusCode.OK)
            {
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.Equal(["accessGranted"], json.RootElement.EnumerateObject().Select(property => property.Name));
                Assert.True(json.RootElement.GetProperty("accessGranted").GetBoolean());
            }
        }
    }

    [Fact]
    public async Task Me_ReturnsCurrentIdentityForValidLoginAccessToken()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var password = IntegrationTestHelpers.CreateValidPassword();
        var user = await helpers.CreateUserWithPasswordAsync(password, "User");
        using var login = await LoginAsync(client, user.Email!, password);
        var session = await IntegrationTestHelpers.ReadSuccessfulLoginAsync(login);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);

        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var responseJson = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            new[] { "email", "roles", "userId" }.Order(StringComparer.Ordinal),
            responseJson.RootElement.EnumerateObject()
                .Select(property => property.Name)
                .Order(StringComparer.Ordinal));
        var current = await response.Content.ReadFromJsonAsync<CurrentUserBody>();
        Assert.NotNull(current);
        Assert.Equal(user.Id, current.UserId);
        Assert.Equal(user.Email, current.Email);
        Assert.Equal([ApplicationRoles.User], current.Roles);
    }

    [Fact]
    public async Task Me_RejectsMissingMalformedExpiredAndInvalidSignatureTokens()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var user = await helpers.CreateUserAsync("User");
        var now = DateTimeOffset.UtcNow;
        var expiredToken = fixture.Factory!.CreateAccessTokenForTests(
            user, now.AddMinutes(-10), now.AddMinutes(-2), roles: [ApplicationRoles.User]);
        var invalidSignature = fixture.Factory.CreateAccessTokenForTests(
            user,
            now.AddMinutes(-1),
            now.AddMinutes(5),
            signingKeyOverride: Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
            roles: [ApplicationRoles.User]);
        var invalidIssuer = fixture.Factory.CreateAccessTokenForTests(
            user,
            now.AddMinutes(-1),
            now.AddMinutes(5),
            issuerOverride: "AICompass.InvalidIssuer",
            audienceOverride: AICompass.Api.Configuration.JwtOptionsValidator.ApprovedAudience,
            roles: [ApplicationRoles.User]);
        var invalidAudience = fixture.Factory.CreateAccessTokenForTests(
            user,
            now.AddMinutes(-1),
            now.AddMinutes(5),
            issuerOverride: AICompass.Api.Configuration.JwtOptionsValidator.ApprovedIssuer,
            audienceOverride: "AICompass.InvalidAudience",
            roles: [ApplicationRoles.User]);

        foreach (var token in new string?[]
                 {
                     null, "not-a-jwt", expiredToken, invalidSignature, invalidIssuer, invalidAudience,
                 })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
            if (token is not null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Fact]
    public async Task PublicCatalogAndHealthEndpointsRemainAnonymous()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var marker = $"it-catalog-{Guid.NewGuid():N}";
        var activeCategorySlug = marker + "-active";
        var inactiveCategorySlug = marker + "-inactive";
        var publicToolSlug = marker + "-public";
        var unpublishedToolSlug = marker + "-unpublished";
        var otherwiseEligibleUnpublishedToolSlug = marker + "-eligible-unpublished";

        using (var scope = fixture.Factory!.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            var activeCategory = new Category
            {
                Name = marker + " active category",
                Slug = activeCategorySlug,
                IsActive = true,
            };
            var inactiveCategory = new Category
            {
                Name = marker + " inactive category",
                Slug = inactiveCategorySlug,
                IsActive = false,
            };
            db.Categories.AddRange(activeCategory, inactiveCategory);
            await db.SaveChangesAsync();
            var otherwiseEligibleUnpublishedTool = new AiTool
            {
                Name = marker + " otherwise eligible unpublished tool",
                Slug = otherwiseEligibleUnpublishedToolSlug,
                ShortDescription = marker,
                OfficialUrl = "https://unpublished.integration.test/tool",
                CategoryId = activeCategory.Id,
                VerificationStatus = VerificationStatus.Verified,
                ApprovalStatus = ApprovalStatus.Approved,
                IsPublished = false,
            };
            db.AiTools.AddRange(
                new AiTool
                {
                    Name = marker + " public tool",
                    Slug = publicToolSlug,
                    ShortDescription = marker,
                    OfficialUrl = "https://public.integration.test/tool",
                    CategoryId = activeCategory.Id,
                    VerificationStatus = VerificationStatus.Verified,
                    ApprovalStatus = ApprovalStatus.Approved,
                    IsPublished = true,
                },
                otherwiseEligibleUnpublishedTool,
                new AiTool
                {
                    Name = marker + " unpublished tool",
                    Slug = unpublishedToolSlug,
                    ShortDescription = marker,
                    OfficialUrl = "https://private.integration.test/tool",
                    CategoryId = activeCategory.Id,
                    VerificationStatus = VerificationStatus.Pending,
                    ApprovalStatus = ApprovalStatus.Pending,
                    IsPublished = false,
                });
            await db.SaveChangesAsync();
            Assert.True(await db.AiTools.AsNoTracking().AnyAsync(tool =>
                tool.Slug == otherwiseEligibleUnpublishedToolSlug &&
                tool.VerificationStatus == VerificationStatus.Verified &&
                tool.ApprovalStatus == ApprovalStatus.Approved &&
                !tool.IsPublished));
        }

        using var categories = await client.GetAsync("/api/categories");
        using var tools = await client.GetAsync($"/api/tools?search={Uri.EscapeDataString(marker)}");
        using var health = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, categories.StatusCode);
        Assert.Equal(HttpStatusCode.OK, tools.StatusCode);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Null(categories.RequestMessage?.Headers.Authorization);
        Assert.Null(tools.RequestMessage?.Headers.Authorization);
        Assert.Null(health.RequestMessage?.Headers.Authorization);
        var categoryBody = await categories.Content.ReadFromJsonAsync<IReadOnlyList<CategoryBody>>();
        Assert.NotNull(categoryBody);
        Assert.Contains(categoryBody, category => category.Slug == activeCategorySlug);
        Assert.DoesNotContain(categoryBody, category => category.Slug == inactiveCategorySlug);

        var toolsBody = await tools.Content.ReadFromJsonAsync<PagedToolsBody>();
        Assert.NotNull(toolsBody);
        Assert.Equal(1, toolsBody.TotalCount);
        var publicTool = Assert.Single(toolsBody.Items);
        Assert.Equal(publicToolSlug, publicTool.Slug);
        Assert.Equal(activeCategorySlug, publicTool.Category?.Slug);
        Assert.DoesNotContain(toolsBody.Items, tool => tool.Slug == unpublishedToolSlug);
        Assert.DoesNotContain(toolsBody.Items, tool => tool.Slug == otherwiseEligibleUnpublishedToolSlug);

        var healthBody = await health.Content.ReadFromJsonAsync<HealthBody>();
        Assert.NotNull(healthBody);
        Assert.Equal("Healthy", healthBody.Status);
        Assert.Equal("AI Compass V2 API", healthBody.Application);
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { Email = email, Password = password }),
        };
        request.Headers.Add("Origin", IntegrationTestApplicationFactory.AllowedOrigin);
        return client.SendAsync(request);
    }

    private sealed record CurrentUserBody(string UserId, string Email, IReadOnlyList<string> Roles);
    private sealed record CategoryBody(int Id, string Name, string Slug, string? Description);
    private sealed record PagedToolsBody(IReadOnlyList<ToolBody> Items, int Page, int PageSize, int TotalCount, int TotalPages);
    private sealed record ToolBody(int Id, string Name, string Slug, string ShortDescription, string OfficialUrl,
        string? LogoUrl, CategoryBody? Category, DateTimeOffset CreatedAt);
    private sealed record HealthBody(string Status, string Application);
}
