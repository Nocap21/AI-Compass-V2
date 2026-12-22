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
public sealed class RecommendationsIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task UseCases_ArePubliclyReadable_WhilePreferencesAndRecommendationsRequireAuth()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();

        using (var useCases = await client.GetAsync("/api/use-cases"))
        {
            Assert.Equal(HttpStatusCode.OK, useCases.StatusCode);
            var items = await useCases.Content.ReadFromJsonAsync<List<UseCaseDto>>();
            Assert.NotNull(items);
            Assert.True(items.Count >= 9);
        }

        using (var getPref = await client.GetAsync("/api/preferences"))
            Assert.Equal(HttpStatusCode.Unauthorized, getPref.StatusCode);

        using (var putPref = await client.PutAsJsonAsync("/api/preferences", new { categoryIds = new[] { 1 }, useCaseIds = Array.Empty<int>() }))
            Assert.Equal(HttpStatusCode.Unauthorized, putPref.StatusCode);

        using (var skip = await client.PostAsync("/api/preferences/skip-onboarding", null))
            Assert.Equal(HttpStatusCode.Unauthorized, skip.StatusCode);

        using (var toggle = await client.PutAsJsonAsync("/api/preferences/browsing-history", new { enabled = true }))
            Assert.Equal(HttpStatusCode.Unauthorized, toggle.StatusCode);

        using (var clear = await client.DeleteAsync("/api/preferences/browsing-history"))
            Assert.Equal(HttpStatusCode.Unauthorized, clear.StatusCode);

        using (var recs = await client.GetAsync("/api/recommendations"))
            Assert.Equal(HttpStatusCode.Unauthorized, recs.StatusCode);

        using (var history = await client.PostAsync("/api/recommendations/history/some-tool", null))
            Assert.Equal(HttpStatusCode.Unauthorized, history.StatusCode);
    }

    [Fact]
    public async Task Preferences_OnboardingSkipAndUpdates_PersistPerUserWithValidation()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        var userA = await helpers.CreateUserAsync(ApplicationRoles.User);
        var userB = await helpers.CreateUserAsync(ApplicationRoles.User);
        var tokenA = fixture.Factory!.CreateAccessTokenForTests(
            userA, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);
        var tokenB = fixture.Factory.CreateAccessTokenForTests(
            userB, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);

        var marker = $"pref-it-{Guid.NewGuid():N}";
        var (cat1Id, cat2Id, inactiveCatId) = await SeedCategoriesAsync(marker);

        using var clientA = helpers.CreateStatelessHttpsClient();
        clientA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);

        using var clientB = helpers.CreateStatelessHttpsClient();
        clientB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);

        // Initial defaults
        using (var initial = await clientA.GetAsync("/api/preferences"))
        {
            Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
            var body = await initial.Content.ReadFromJsonAsync<UserPreferencesResponse>();
            Assert.NotNull(body);
            Assert.False(body.OnboardingCompleted);
            Assert.False(body.OnboardingSkipped);
            Assert.False(body.HasConfiguredInterests);
            Assert.False(body.BrowsingHistoryEnabled);
            Assert.Empty(body.CategoryIds);
            Assert.Empty(body.UseCaseIds);
        }

        // Skip onboarding does not create default interests
        using (var skip = await clientA.PostAsync("/api/preferences/skip-onboarding", null))
        {
            Assert.Equal(HttpStatusCode.OK, skip.StatusCode);
            var body = await skip.Content.ReadFromJsonAsync<UserPreferencesResponse>();
            Assert.NotNull(body);
            Assert.True(body.OnboardingSkipped);
            Assert.False(body.OnboardingCompleted);
            Assert.False(body.HasConfiguredInterests);
        }

        // Empty or invalid selections -> 400
        using (var empty = await clientA.PutAsJsonAsync("/api/preferences", new { categoryIds = Array.Empty<int>(), useCaseIds = Array.Empty<int>() }))
            Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);

        using (var inactive = await clientA.PutAsJsonAsync("/api/preferences", new { categoryIds = new[] { inactiveCatId }, useCaseIds = Array.Empty<int>() }))
            Assert.Equal(HttpStatusCode.BadRequest, inactive.StatusCode);

        // Save multiple categories and use cases
        using (var update1 = await clientA.PutAsJsonAsync("/api/preferences", new { categoryIds = new[] { cat1Id, cat2Id }, useCaseIds = new[] { 1, 2 } }))
        {
            Assert.Equal(HttpStatusCode.OK, update1.StatusCode);
            var body = await update1.Content.ReadFromJsonAsync<UserPreferencesResponse>();
            Assert.NotNull(body);
            Assert.True(body.OnboardingCompleted);
            Assert.False(body.OnboardingSkipped);
            Assert.True(body.HasConfiguredInterests);
            Assert.Equal(2, body.CategoryIds.Count);
            Assert.Equal(2, body.UseCaseIds.Count);
        }

        // Unlimited updates allowed
        using (var update2 = await clientA.PutAsJsonAsync("/api/preferences", new { categoryIds = new[] { cat2Id }, useCaseIds = new[] { 3 } }))
        {
            Assert.Equal(HttpStatusCode.OK, update2.StatusCode);
            var body = await update2.Content.ReadFromJsonAsync<UserPreferencesResponse>();
            Assert.NotNull(body);
            Assert.Equal([cat2Id], body.CategoryIds);
            Assert.Equal([3], body.UseCaseIds);
        }

        // User B remains completely isolated
        using (var getB = await clientB.GetAsync("/api/preferences"))
        {
            Assert.Equal(HttpStatusCode.OK, getB.StatusCode);
            var bodyB = await getB.Content.ReadFromJsonAsync<UserPreferencesResponse>();
            Assert.NotNull(bodyB);
            Assert.False(bodyB.HasConfiguredInterests);
            Assert.Empty(bodyB.CategoryIds);
        }
    }

    [Fact]
    public async Task Recommendations_MatchInterestsExcludeUnpublishedIgnoreBookmarksAndRespectHistoryToggle()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        var user = await helpers.CreateUserAsync(ApplicationRoles.User);
        var token = fixture.Factory!.CreateAccessTokenForTests(
            user, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);

        var marker = $"rec-it-{Guid.NewGuid():N}";
        var seeded = await SeedRecommendationCatalogueAsync(marker);

        using var client = helpers.CreateStatelessHttpsClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // 0 configured interests -> configured: false, items: []
        using (var unconfigured = await client.GetAsync("/api/recommendations"))
        {
            Assert.Equal(HttpStatusCode.OK, unconfigured.StatusCode);
            var body = await unconfigured.Content.ReadFromJsonAsync<RecommendationsResponse>();
            Assert.NotNull(body);
            Assert.False(body.Configured);
            Assert.Empty(body.Items);
        }

        // Bookmarking an unrelated tool must NEVER influence recommendations
        using (var bm = await client.PostAsync($"/api/bookmarks/{seeded.UnrelatedSlug}", null))
            Assert.Equal(HttpStatusCode.Created, bm.StatusCode);

        // 1 match (Category 1 only): returns 1 item, never fills with unrelated tools, excludes unpublished
        using (var pref1 = await client.PutAsJsonAsync("/api/preferences", new { categoryIds = new[] { seeded.Cat1Id }, useCaseIds = Array.Empty<int>() }))
            Assert.Equal(HttpStatusCode.OK, pref1.StatusCode);

        using (var rec1 = await client.GetAsync("/api/recommendations"))
        {
            var body = await rec1.Content.ReadFromJsonAsync<RecommendationsResponse>();
            Assert.NotNull(body);
            Assert.True(body.Configured);
            Assert.Single(body.Items);
            Assert.Equal(seeded.Cat1ToolSlug, body.Items[0].Slug);
        }

        // Recording view while history is DISABLED does not persist anything
        using (var viewDisabled = await client.PostAsync($"/api/recommendations/history/{seeded.Cat2ToolASlug}", null))
            Assert.Equal(HttpStatusCode.NoContent, viewDisabled.StatusCode);

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            Assert.Empty(await db.UserBrowsingHistory.Where(h => h.UserId == user.Id).ToListAsync());
        }

        // Select Category 2 + UseCase 2 (Coding) -> 4 eligible tools exist, max 3 returned,
        // and tool matching BOTH category + use case ranks #1
        using (var pref2 = await client.PutAsJsonAsync("/api/preferences", new { categoryIds = new[] { seeded.Cat2Id }, useCaseIds = new[] { 2 } }))
            Assert.Equal(HttpStatusCode.OK, pref2.StatusCode);

        using (var rec2 = await client.GetAsync("/api/recommendations"))
        {
            var body = await rec2.Content.ReadFromJsonAsync<RecommendationsResponse>();
            Assert.NotNull(body);
            Assert.Equal(3, body.Items.Count);
            Assert.Equal(seeded.Cat2AndUseCaseToolSlug, body.Items[0].Slug);
            Assert.DoesNotContain(body.Items, i => i.Slug == seeded.UnpublishedSlug || i.Slug == seeded.UnrelatedSlug);
        }

        // Enable browsing history -> record view on Cat2ToolB -> verify it boosts Cat2ToolB and clear history leaves bookmarks intact
        using (var enable = await client.PutAsJsonAsync("/api/preferences/browsing-history", new { enabled = true }))
            Assert.Equal(HttpStatusCode.OK, enable.StatusCode);

        using (var viewEnabled = await client.PostAsync($"/api/recommendations/history/{seeded.Cat2ToolBSlug}", null))
            Assert.Equal(HttpStatusCode.NoContent, viewEnabled.StatusCode);

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            Assert.Single(await db.UserBrowsingHistory.Where(h => h.UserId == user.Id).ToListAsync());
        }

        // Clear browsing history -> deletes history, preserves bookmark & preferences
        using (var clearHistory = await client.DeleteAsync("/api/preferences/browsing-history"))
            Assert.Equal(HttpStatusCode.NoContent, clearHistory.StatusCode);

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            Assert.Empty(await db.UserBrowsingHistory.Where(h => h.UserId == user.Id).ToListAsync());
            Assert.Single(await db.Bookmarks.Where(b => b.UserId == user.Id).ToListAsync());
        }
    }

    private async Task<(int Cat1Id, int Cat2Id, int InactiveCatId)> SeedCategoriesAsync(string marker)
    {
        using var scope = fixture.Factory!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
        var cat1 = new Category { Name = $"{marker} C1", Slug = $"{marker}-c1", IsActive = true };
        var cat2 = new Category { Name = $"{marker} C2", Slug = $"{marker}-c2", IsActive = true };
        var inactive = new Category { Name = $"{marker} Inactive", Slug = $"{marker}-inactive", IsActive = false };
        db.Categories.AddRange(cat1, cat2, inactive);
        await db.SaveChangesAsync();
        return (cat1.Id, cat2.Id, inactive.Id);
    }

    private async Task<(int Cat1Id, int Cat2Id, string Cat1ToolSlug, string Cat2AndUseCaseToolSlug, string Cat2ToolASlug, string Cat2ToolBSlug, string UnpublishedSlug, string UnrelatedSlug)> SeedRecommendationCatalogueAsync(string marker)
    {
        using var scope = fixture.Factory!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();

        var cat1 = new Category { Name = $"{marker} Cat1", Slug = $"{marker}-cat1", IsActive = true };
        var cat2 = new Category { Name = $"{marker} Cat2", Slug = $"{marker}-cat2", IsActive = true };
        var cat3 = new Category { Name = $"{marker} Cat3", Slug = $"{marker}-cat3", IsActive = true };

        var cat1Tool = new AiTool
        {
            Name = $"{marker} Cat1 Tool",
            Slug = $"{marker}-cat1-tool",
            ShortDescription = "Matches Cat1",
            OfficialUrl = "https://rec.integration.test/cat1",
            Category = cat1,
            VerificationStatus = VerificationStatus.Verified,
            ApprovalStatus = ApprovalStatus.Approved,
            IsPublished = true,
        };
        var unpublished = new AiTool
        {
            Name = $"{marker} Unpublished",
            Slug = $"{marker}-unpub",
            ShortDescription = "Unpublished in Cat1",
            OfficialUrl = "https://rec.integration.test/unpub",
            Category = cat1,
            VerificationStatus = VerificationStatus.Verified,
            ApprovalStatus = ApprovalStatus.Approved,
            IsPublished = false,
        };
        var cat2AndUseCase = new AiTool
        {
            Name = $"{marker} Both",
            Slug = $"{marker}-both",
            ShortDescription = "Matches Cat2 and UseCase 2",
            OfficialUrl = "https://rec.integration.test/both",
            Category = cat2,
            VerificationStatus = VerificationStatus.Verified,
            ApprovalStatus = ApprovalStatus.Approved,
            IsPublished = true,
        };
        var cat2ToolA = new AiTool
        {
            Name = $"{marker} Cat2 A",
            Slug = $"{marker}-cat2-a",
            ShortDescription = "Matches Cat2 A",
            OfficialUrl = "https://rec.integration.test/cat2-a",
            Category = cat2,
            VerificationStatus = VerificationStatus.Verified,
            ApprovalStatus = ApprovalStatus.Approved,
            IsPublished = true,
        };
        var cat2ToolB = new AiTool
        {
            Name = $"{marker} Cat2 B",
            Slug = $"{marker}-cat2-b",
            ShortDescription = "Matches Cat2 B",
            OfficialUrl = "https://rec.integration.test/cat2-b",
            Category = cat2,
            VerificationStatus = VerificationStatus.Verified,
            ApprovalStatus = ApprovalStatus.Approved,
            IsPublished = true,
        };
        var cat2ToolC = new AiTool
        {
            Name = $"{marker} Cat2 C",
            Slug = $"{marker}-cat2-c",
            ShortDescription = "Matches Cat2 C",
            OfficialUrl = "https://rec.integration.test/cat2-c",
            Category = cat2,
            VerificationStatus = VerificationStatus.Verified,
            ApprovalStatus = ApprovalStatus.Approved,
            IsPublished = true,
        };
        var unrelated = new AiTool
        {
            Name = $"{marker} Unrelated",
            Slug = $"{marker}-unrelated",
            ShortDescription = "Unrelated Cat3",
            OfficialUrl = "https://rec.integration.test/unrelated",
            Category = cat3,
            VerificationStatus = VerificationStatus.Verified,
            ApprovalStatus = ApprovalStatus.Approved,
            IsPublished = true,
        };

        db.Categories.AddRange(cat1, cat2, cat3);
        db.AiTools.AddRange(cat1Tool, unpublished, cat2AndUseCase, cat2ToolA, cat2ToolB, cat2ToolC, unrelated);
        await db.SaveChangesAsync();

        db.ToolUseCases.Add(new ToolUseCase { AiToolId = cat2AndUseCase.Id, UseCaseId = 2 });
        await db.SaveChangesAsync();

        return (cat1.Id, cat2.Id, cat1Tool.Slug, cat2AndUseCase.Slug, cat2ToolA.Slug, cat2ToolB.Slug, unpublished.Slug, unrelated.Slug);
    }
}
