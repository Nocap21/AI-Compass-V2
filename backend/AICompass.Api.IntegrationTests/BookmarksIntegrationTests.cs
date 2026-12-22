using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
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
public sealed class BookmarksIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task UnauthenticatedRequests_ReturnUnauthorized()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();

        using (var getAll = await client.GetAsync("/api/bookmarks"))
            Assert.Equal(HttpStatusCode.Unauthorized, getAll.StatusCode);

        using (var getStatus = await client.GetAsync("/api/bookmarks/some-tool"))
            Assert.Equal(HttpStatusCode.Unauthorized, getStatus.StatusCode);

        using (var add = await client.PostAsync("/api/bookmarks/some-tool", null))
            Assert.Equal(HttpStatusCode.Unauthorized, add.StatusCode);

        using (var remove = await client.DeleteAsync("/api/bookmarks/some-tool"))
            Assert.Equal(HttpStatusCode.Unauthorized, remove.StatusCode);

        using (var import = await client.PostAsJsonAsync("/api/bookmarks/import", new { slugs = new[] { "some-tool" } }))
            Assert.Equal(HttpStatusCode.Unauthorized, import.StatusCode);
    }

    [Fact]
    public async Task AuthenticatedUser_CanAddRetrieveCheckAndRemoveBookmarksIdempotently()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        var user = await helpers.CreateUserAsync(ApplicationRoles.User);
        var token = fixture.Factory!.CreateAccessTokenForTests(
            user, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);

        var marker = $"bm-it-{Guid.NewGuid():N}";
        var publishedSlug = $"{marker}-published";
        var unpublishedSlug = $"{marker}-unpublished";

        await SeedToolsAsync(marker, publishedSlug, unpublishedSlug);

        using var client = helpers.CreateStatelessHttpsClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Missing or unpublished tools return 404
        using (var missing = await client.PostAsync($"/api/bookmarks/{marker}-does-not-exist", null))
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        using (var unpublished = await client.PostAsync($"/api/bookmarks/{unpublishedSlug}", null))
            Assert.Equal(HttpStatusCode.NotFound, unpublished.StatusCode);

        // Add bookmark -> 201 Created
        using (var created = await client.PostAsync($"/api/bookmarks/{publishedSlug}", null))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var body = await created.Content.ReadFromJsonAsync<BookmarkItemDto>();
            Assert.NotNull(body);
            Assert.Equal(publishedSlug, body.Slug);
        }

        // Duplicate add -> 200 OK, still only 1 DB row
        using (var duplicate = await client.PostAsync($"/api/bookmarks/{publishedSlug}", null))
            Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);

        // Status check
        using (var status = await client.GetAsync($"/api/bookmarks/{publishedSlug}"))
        {
            Assert.Equal(HttpStatusCode.OK, status.StatusCode);
            var statusBody = await status.Content.ReadFromJsonAsync<BookmarkStatusResponse>();
            Assert.NotNull(statusBody);
            Assert.True(statusBody.IsBookmarked);
            Assert.NotNull(statusBody.BookmarkedAt);
        }

        // List bookmarks
        using (var list = await client.GetAsync("/api/bookmarks"))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            var items = await list.Content.ReadFromJsonAsync<List<BookmarkItemDto>>();
            Assert.NotNull(items);
            Assert.Single(items, item => item.Slug == publishedSlug);
        }

        // Remove bookmark
        using (var deleted = await client.DeleteAsync($"/api/bookmarks/{publishedSlug}"))
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        using (var deleteAgain = await client.DeleteAsync($"/api/bookmarks/{publishedSlug}"))
            Assert.Equal(HttpStatusCode.NotFound, deleteAgain.StatusCode);

        using (var statusAfter = await client.GetAsync($"/api/bookmarks/{publishedSlug}"))
        {
            Assert.Equal(HttpStatusCode.OK, statusAfter.StatusCode);
            var statusBody = await statusAfter.Content.ReadFromJsonAsync<BookmarkStatusResponse>();
            Assert.NotNull(statusBody);
            Assert.False(statusBody.IsBookmarked);
        }
    }

    [Fact]
    public async Task Import_MergesIdempotentlyAndEnforcesTwoUserIsolation()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        var userA = await helpers.CreateUserAsync(ApplicationRoles.User);
        var userB = await helpers.CreateUserAsync(ApplicationRoles.User);
        var tokenA = fixture.Factory!.CreateAccessTokenForTests(
            userA, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);
        var tokenB = fixture.Factory.CreateAccessTokenForTests(
            userB, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);

        var marker = $"bm-iso-{Guid.NewGuid():N}";
        var slug1 = $"{marker}-one";
        var slug2 = $"{marker}-two";
        var unpublishedSlug = $"{marker}-unpub";
        await SeedToolsAsync(marker, slug1, unpublishedSlug, slug2);

        using var clientA = helpers.CreateStatelessHttpsClient();
        clientA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);

        using var clientB = helpers.CreateStatelessHttpsClient();
        clientB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);

        // User A bookmarks slug1 first
        using (var preAdd = await clientA.PostAsync($"/api/bookmarks/{slug1}", null))
            Assert.Equal(HttpStatusCode.Created, preAdd.StatusCode);

        // User A imports [slug1, slug2, slug2, unpublishedSlug, missing]
        using (var import1 = await clientA.PostAsJsonAsync("/api/bookmarks/import", new
        {
            slugs = new[] { slug1, $" {slug2} ", slug2, unpublishedSlug, "missing-slug", "  " },
        }))
        {
            Assert.Equal(HttpStatusCode.OK, import1.StatusCode);
            var body = await import1.Content.ReadFromJsonAsync<BookmarkImportResponse>();
            Assert.NotNull(body);
            Assert.Equal(1, body.ImportedCount);
            Assert.Equal(1, body.AlreadyBookmarkedCount);
            Assert.Contains(unpublishedSlug, body.IgnoredSlugs);
            Assert.Contains("missing-slug", body.IgnoredSlugs);
            Assert.Equal(2, body.Bookmarks.Count);
        }

        // Retry same import -> idempotent (0 imported, 2 already bookmarked)
        using (var importRetry = await clientA.PostAsJsonAsync("/api/bookmarks/import", new
        {
            slugs = new[] { slug1, slug2 },
        }))
        {
            Assert.Equal(HttpStatusCode.OK, importRetry.StatusCode);
            var body = await importRetry.Content.ReadFromJsonAsync<BookmarkImportResponse>();
            Assert.NotNull(body);
            Assert.Equal(0, body.ImportedCount);
            Assert.Equal(2, body.AlreadyBookmarkedCount);
            Assert.Equal(2, body.Bookmarks.Count);
        }

        // User B sees 0 bookmarks and cannot delete User A's bookmark
        using (var listB = await clientB.GetAsync("/api/bookmarks"))
        {
            Assert.Equal(HttpStatusCode.OK, listB.StatusCode);
            var itemsB = await listB.Content.ReadFromJsonAsync<List<BookmarkItemDto>>();
            Assert.NotNull(itemsB);
            Assert.Empty(itemsB);
        }

        using (var deleteB = await clientB.DeleteAsync($"/api/bookmarks/{slug1}"))
            Assert.Equal(HttpStatusCode.NotFound, deleteB.StatusCode);

        // User A still has 2 bookmarks
        using (var listA = await clientA.GetAsync("/api/bookmarks"))
        {
            var itemsA = await listA.Content.ReadFromJsonAsync<List<BookmarkItemDto>>();
            Assert.NotNull(itemsA);
            Assert.Equal(2, itemsA.Count);
        }
    }

    [Fact]
    public async Task DatabaseUniqueConstraint_AndConcurrentAdds_PreventDuplicates()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        var user = await helpers.CreateUserAsync(ApplicationRoles.User);
        var token = fixture.Factory!.CreateAccessTokenForTests(
            user, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);

        var marker = $"bm-conc-{Guid.NewGuid():N}";
        var slug = $"{marker}-tool";
        var toolId = await SeedToolsAsync(marker, slug, $"{marker}-unpub");

        // Concurrent HTTP POSTs from a shared barrier
        using var client1 = helpers.CreateStatelessHttpsClient();
        using var client2 = helpers.CreateStatelessHttpsClient();
        client1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        client2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var t1 = Task.Run(async () => { await gate.Task; return await client1.PostAsync($"/api/bookmarks/{slug}", null); });
        var t2 = Task.Run(async () => { await gate.Task; return await client2.PostAsync($"/api/bookmarks/{slug}", null); });
        gate.SetResult();
        var responses = await Task.WhenAll(t1, t2);

        foreach (var response in responses)
        {
            Assert.True(
                response.StatusCode == HttpStatusCode.Created || response.StatusCode == HttpStatusCode.OK,
                $"Unexpected status code: {response.StatusCode}");
            response.Dispose();
        }

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            var count = await db.Bookmarks.CountAsync(b => b.UserId == user.Id && b.AiToolId == toolId);
            Assert.Equal(1, count);

            // Direct duplicate insert must violate UX_Bookmarks_UserId_AiToolId
            db.Bookmarks.Add(new Bookmark { UserId = user.Id, AiToolId = toolId });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
    }

    private async Task<int> SeedToolsAsync(string marker, string publishedSlug, string unpublishedSlug, string? secondPublishedSlug = null)
    {
        using var scope = fixture.Factory!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();

        var category = new Category { Name = $"{marker} Cat", Slug = $"{marker}-cat", IsActive = true };
        var published = new AiTool
        {
            Name = $"{marker} Published",
            Slug = publishedSlug,
            ShortDescription = "Published tool",
            OfficialUrl = "https://bookmarks.integration.test/published",
            Category = category,
            VerificationStatus = VerificationStatus.Verified,
            ApprovalStatus = ApprovalStatus.Approved,
            IsPublished = true,
        };
        var unpublished = new AiTool
        {
            Name = $"{marker} Unpublished",
            Slug = unpublishedSlug,
            ShortDescription = "Unpublished tool",
            OfficialUrl = "https://bookmarks.integration.test/unpublished",
            Category = category,
            VerificationStatus = VerificationStatus.Verified,
            ApprovalStatus = ApprovalStatus.Approved,
            IsPublished = false,
        };

        db.Categories.Add(category);
        db.AiTools.AddRange(published, unpublished);

        if (secondPublishedSlug is not null)
        {
            db.AiTools.Add(new AiTool
            {
                Name = $"{marker} Published 2",
                Slug = secondPublishedSlug,
                ShortDescription = "Second published tool",
                OfficialUrl = "https://bookmarks.integration.test/published-2",
                Category = category,
                VerificationStatus = VerificationStatus.Verified,
                ApprovalStatus = ApprovalStatus.Approved,
                IsPublished = true,
            });
        }

        await db.SaveChangesAsync();
        return published.Id;
    }
}
