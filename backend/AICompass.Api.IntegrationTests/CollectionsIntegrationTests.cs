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
public sealed class CollectionsIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task UnauthenticatedRequests_ReturnUnauthorized()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();

        using (var list = await client.GetAsync("/api/collections"))
            Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);

        using (var create = await client.PostAsJsonAsync("/api/collections", new { name = "My List" }))
            Assert.Equal(HttpStatusCode.Unauthorized, create.StatusCode);

        using (var get = await client.GetAsync("/api/collections/1"))
            Assert.Equal(HttpStatusCode.Unauthorized, get.StatusCode);

        using (var update = await client.PutAsJsonAsync("/api/collections/1", new { name = "Renamed" }))
            Assert.Equal(HttpStatusCode.Unauthorized, update.StatusCode);

        using (var delete = await client.DeleteAsync("/api/collections/1"))
            Assert.Equal(HttpStatusCode.Unauthorized, delete.StatusCode);

        using (var addTool = await client.PostAsync("/api/collections/1/tools/some-tool", null))
            Assert.Equal(HttpStatusCode.Unauthorized, addTool.StatusCode);

        using (var removeTool = await client.DeleteAsync("/api/collections/1/tools/some-tool"))
            Assert.Equal(HttpStatusCode.Unauthorized, removeTool.StatusCode);
    }

    [Fact]
    public async Task OwnerCanCrudCollectionsAndManageMultipleCollectionMembershipsIndependentlyOfBookmarks()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        var user = await helpers.CreateUserAsync(ApplicationRoles.User);
        var token = fixture.Factory!.CreateAccessTokenForTests(
            user, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);

        var marker = $"col-it-{Guid.NewGuid():N}";
        var slug = $"{marker}-tool";
        var unpublishedSlug = $"{marker}-unpub";
        await SeedToolsAsync(marker, slug, unpublishedSlug);

        using var client = helpers.CreateStatelessHttpsClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Invalid input validation
        using (var invalid = await client.PostAsJsonAsync("/api/collections", new { name = "   ", description = "Test" }))
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        // Create two collections
        int col1Id;
        using (var create1 = await client.PostAsJsonAsync("/api/collections", new { name = "Writing Stack", description = "Daily writing tools" }))
        {
            Assert.Equal(HttpStatusCode.Created, create1.StatusCode);
            var body = await create1.Content.ReadFromJsonAsync<CollectionDetailDto>();
            Assert.NotNull(body);
            Assert.Equal("Writing Stack", body.Name);
            Assert.Equal("Daily writing tools", body.Description);
            col1Id = body.Id;
        }

        int col2Id;
        using (var create2 = await client.PostAsJsonAsync("/api/collections", new { name = "Research Stack", description = (string?)null }))
        {
            Assert.Equal(HttpStatusCode.Created, create2.StatusCode);
            var body = await create2.Content.ReadFromJsonAsync<CollectionDetailDto>();
            Assert.NotNull(body);
            col2Id = body.Id;
        }

        // Add tool WITHOUT bookmarking it -> succeeds; add same tool to second collection -> succeeds
        using (var add1 = await client.PostAsync($"/api/collections/{col1Id}/tools/{slug}", null))
            Assert.Equal(HttpStatusCode.Created, add1.StatusCode);

        using (var add2 = await client.PostAsync($"/api/collections/{col2Id}/tools/{slug}", null))
            Assert.Equal(HttpStatusCode.Created, add2.StatusCode);

        // Duplicate membership in col1 -> 409 Conflict
        using (var dup = await client.PostAsync($"/api/collections/{col1Id}/tools/{slug}", null))
            Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);

        // Missing or unpublished tool -> 404 NotFound
        using (var unpub = await client.PostAsync($"/api/collections/{col1Id}/tools/{unpublishedSlug}", null))
            Assert.Equal(HttpStatusCode.NotFound, unpub.StatusCode);

        using (var missing = await client.PostAsync($"/api/collections/{col1Id}/tools/{marker}-missing", null))
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        // Bookmark tool, then remove bookmark -> collection membership must remain intact
        using (var bmAdd = await client.PostAsync($"/api/bookmarks/{slug}", null))
            Assert.Equal(HttpStatusCode.Created, bmAdd.StatusCode);
        using (var bmDel = await client.DeleteAsync($"/api/bookmarks/{slug}"))
            Assert.Equal(HttpStatusCode.NoContent, bmDel.StatusCode);

        using (var getCol1 = await client.GetAsync($"/api/collections/{col1Id}"))
        {
            Assert.Equal(HttpStatusCode.OK, getCol1.StatusCode);
            var detail = await getCol1.Content.ReadFromJsonAsync<CollectionDetailDto>();
            Assert.NotNull(detail);
            Assert.Equal(1, detail.ItemCount);
            Assert.Single(detail.Items, item => item.Slug == slug);
        }

        // Rename collection
        using (var update = await client.PutAsJsonAsync($"/api/collections/{col1Id}", new { name = "Updated Writing Stack", description = "Updated desc" }))
        {
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
            var updated = await update.Content.ReadFromJsonAsync<CollectionDetailDto>();
            Assert.NotNull(updated);
            Assert.Equal("Updated Writing Stack", updated.Name);
            Assert.Equal("Updated desc", updated.Description);
        }

        // Remove tool from col1
        using (var removeTool = await client.DeleteAsync($"/api/collections/{col1Id}/tools/{slug}"))
            Assert.Equal(HttpStatusCode.NoContent, removeTool.StatusCode);

        using (var removeToolAgain = await client.DeleteAsync($"/api/collections/{col1Id}/tools/{slug}"))
            Assert.Equal(HttpStatusCode.NotFound, removeToolAgain.StatusCode);

        // Re-bookmark tool, then delete col2 -> bookmark and AiTool must remain intact
        using (var bmReAdd = await client.PostAsync($"/api/bookmarks/{slug}", null))
            Assert.Equal(HttpStatusCode.Created, bmReAdd.StatusCode);

        using (var deleteCol2 = await client.DeleteAsync($"/api/collections/{col2Id}"))
            Assert.Equal(HttpStatusCode.NoContent, deleteCol2.StatusCode);

        using (var getDeleted = await client.GetAsync($"/api/collections/{col2Id}"))
            Assert.Equal(HttpStatusCode.NotFound, getDeleted.StatusCode);

        using (var bmCheck = await client.GetAsync($"/api/bookmarks/{slug}"))
        {
            Assert.Equal(HttpStatusCode.OK, bmCheck.StatusCode);
            var status = await bmCheck.Content.ReadFromJsonAsync<BookmarkStatusResponse>();
            Assert.NotNull(status);
            Assert.True(status.IsBookmarked);
        }
    }

    [Fact]
    public async Task CrossUserAccess_IsBlockedWithNotFound()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        var owner = await helpers.CreateUserAsync(ApplicationRoles.User);
        var otherUser = await helpers.CreateUserAsync(ApplicationRoles.User);
        var ownerToken = fixture.Factory!.CreateAccessTokenForTests(
            owner, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);
        var otherToken = fixture.Factory.CreateAccessTokenForTests(
            otherUser, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);

        var marker = $"col-iso-{Guid.NewGuid():N}";
        var slug = $"{marker}-tool";
        await SeedToolsAsync(marker, slug, $"{marker}-unpub");

        using var ownerClient = helpers.CreateStatelessHttpsClient();
        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

        using var otherClient = helpers.CreateStatelessHttpsClient();
        otherClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherToken);

        int collectionId;
        using (var create = await ownerClient.PostAsJsonAsync("/api/collections", new { name = "Owner Private", description = "Secret" }))
        {
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            collectionId = (await create.Content.ReadFromJsonAsync<CollectionDetailDto>())!.Id;
        }

        using (var add = await ownerClient.PostAsync($"/api/collections/{collectionId}/tools/{slug}", null))
            Assert.Equal(HttpStatusCode.Created, add.StatusCode);

        // Other user's list does not include owner's collection
        using (var otherList = await otherClient.GetAsync("/api/collections"))
        {
            Assert.Equal(HttpStatusCode.OK, otherList.StatusCode);
            var items = await otherList.Content.ReadFromJsonAsync<List<CollectionSummaryDto>>();
            Assert.NotNull(items);
            Assert.DoesNotContain(items, c => c.Id == collectionId);
        }

        // Other user gets 404 on every single-collection endpoint
        using (var get = await otherClient.GetAsync($"/api/collections/{collectionId}"))
            Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);

        using (var put = await otherClient.PutAsJsonAsync($"/api/collections/{collectionId}", new { name = "Hijacked" }))
            Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);

        using (var delete = await otherClient.DeleteAsync($"/api/collections/{collectionId}"))
            Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);

        using (var addTool = await otherClient.PostAsync($"/api/collections/{collectionId}/tools/{slug}", null))
            Assert.Equal(HttpStatusCode.NotFound, addTool.StatusCode);

        using (var removeTool = await otherClient.DeleteAsync($"/api/collections/{collectionId}/tools/{slug}"))
            Assert.Equal(HttpStatusCode.NotFound, removeTool.StatusCode);
    }

    [Fact]
    public async Task DatabaseUniqueConstraint_AndConcurrentAdds_PreventDuplicateMembership()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        var user = await helpers.CreateUserAsync(ApplicationRoles.User);
        var token = fixture.Factory!.CreateAccessTokenForTests(
            user, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);

        var marker = $"col-conc-{Guid.NewGuid():N}";
        var slug = $"{marker}-tool";
        var toolId = await SeedToolsAsync(marker, slug, $"{marker}-unpub");

        using var client1 = helpers.CreateStatelessHttpsClient();
        using var client2 = helpers.CreateStatelessHttpsClient();
        client1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        client2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        int collectionId;
        using (var create = await client1.PostAsJsonAsync("/api/collections", new { name = "Concurrency Test" }))
        {
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            collectionId = (await create.Content.ReadFromJsonAsync<CollectionDetailDto>())!.Id;
        }

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var t1 = Task.Run(async () => { await gate.Task; return await client1.PostAsync($"/api/collections/{collectionId}/tools/{slug}", null); });
        var t2 = Task.Run(async () => { await gate.Task; return await client2.PostAsync($"/api/collections/{collectionId}/tools/{slug}", null); });
        gate.SetResult();
        var responses = await Task.WhenAll(t1, t2);

        var statuses = responses.Select(r => r.StatusCode).ToArray();
        foreach (var response in responses) response.Dispose();

        Assert.Contains(HttpStatusCode.Created, statuses);
        Assert.Contains(HttpStatusCode.Conflict, statuses);

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            var count = await db.CollectionItems.CountAsync(ci => ci.CollectionId == collectionId && ci.AiToolId == toolId);
            Assert.Equal(1, count);

            // Direct duplicate insert must violate UX_CollectionItems_CollectionId_AiToolId
            db.CollectionItems.Add(new CollectionItem { CollectionId = collectionId, AiToolId = toolId });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
    }

    private async Task<int> SeedToolsAsync(string marker, string publishedSlug, string unpublishedSlug)
    {
        using var scope = fixture.Factory!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();

        var category = new Category { Name = $"{marker} Cat", Slug = $"{marker}-cat", IsActive = true };
        var published = new AiTool
        {
            Name = $"{marker} Published",
            Slug = publishedSlug,
            ShortDescription = "Published tool",
            OfficialUrl = "https://collections.integration.test/published",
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
            OfficialUrl = "https://collections.integration.test/unpublished",
            Category = category,
            VerificationStatus = VerificationStatus.Verified,
            ApprovalStatus = ApprovalStatus.Approved,
            IsPublished = false,
        };

        db.Categories.Add(category);
        db.AiTools.AddRange(published, unpublished);
        await db.SaveChangesAsync();
        return published.Id;
    }
}
