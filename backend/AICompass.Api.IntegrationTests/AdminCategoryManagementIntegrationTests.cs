using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AICompass.Api.Authorization;
using AICompass.Api.Data;
using AICompass.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class AdminCategoryManagementIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task AdminCanManageCategoriesWithoutBreakingToolsOrPublicContract()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        using (var anonymous = await client.GetAsync("/api/admin/categories"))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var user = await helpers.CreateUserAsync(ApplicationRoles.User);
        var userToken = fixture.Factory!.CreateAccessTokenForTests(user, DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);
        using (var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/categories"))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userToken);
            using var forbidden = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        var admin = await helpers.CreateUserAsync(ApplicationRoles.Admin);
        var adminToken = fixture.Factory.CreateAccessTokenForTests(admin, DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.Admin]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var marker = $"category-it-{Guid.NewGuid():N}";
        var inactive = new Category { Name = marker + " inactive", Slug = marker + "-inactive", IsActive = false };
        var linked = new Category { Name = marker + " linked", Slug = marker + "-linked", IsActive = true };
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            db.Categories.AddRange(inactive, linked);
            db.AiTools.Add(new AiTool
            {
                Name = marker + " tool", Slug = marker + "-tool", ShortDescription = "Related record",
                OfficialUrl = "https://category.integration.test/tool", Category = linked,
            });
            await db.SaveChangesAsync();
        }

        using var search = await client.GetAsync($"/api/admin/categories?search={Uri.EscapeDataString(marker)}");
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        using var searchJson = JsonDocument.Parse(await search.Content.ReadAsStringAsync());
        var searched = searchJson.RootElement.EnumerateArray().ToArray();
        Assert.Equal(2, searched.Length);
        var inactiveEntry = Assert.Single(searched, item => item.GetProperty("id").GetInt32() == inactive.Id);
        Assert.False(inactiveEntry.GetProperty("isActive").GetBoolean());
        Assert.Equal(0, inactiveEntry.GetProperty("toolCount").GetInt32());
        Assert.Equal(1, searched.Single(item => item.GetProperty("id").GetInt32() == linked.Id).GetProperty("toolCount").GetInt32());

        using var created = await client.PostAsJsonAsync("/api/admin/categories", new { Name = marker + " new", Description = "New category." });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var createdJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var createdId = createdJson.RootElement.GetProperty("id").GetInt32();
        Assert.True(createdJson.RootElement.GetProperty("isActive").GetBoolean());
        var firstSlug = createdJson.RootElement.GetProperty("slug").GetString();

        using var duplicate = await client.PostAsJsonAsync("/api/admin/categories", new { Name = marker + " new", Description = (string?)null });
        Assert.Equal(HttpStatusCode.Created, duplicate.StatusCode);
        using var duplicateJson = JsonDocument.Parse(await duplicate.Content.ReadAsStringAsync());
        Assert.NotEqual(firstSlug, duplicateJson.RootElement.GetProperty("slug").GetString());

        using var invalid = await client.PostAsJsonAsync("/api/admin/categories", new { Name = "   ", Description = "Invalid." });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        using var update = await client.PutAsJsonAsync($"/api/admin/categories/{linked.Id}", new { Name = marker + " new", Description = "Updated." });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        using var updatedJson = JsonDocument.Parse(await update.Content.ReadAsStringAsync());
        Assert.Equal(1, updatedJson.RootElement.GetProperty("toolCount").GetInt32());
        Assert.Equal("Updated.", updatedJson.RootElement.GetProperty("description").GetString());
        Assert.NotEqual(firstSlug, updatedJson.RootElement.GetProperty("slug").GetString());
        Assert.True(updatedJson.RootElement.GetProperty("isActive").GetBoolean());
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            Assert.True(await db.AiTools.AnyAsync(tool => tool.Slug == marker + "-tool" && tool.CategoryId == linked.Id));
        }

        using var missingGet = await client.GetAsync("/api/admin/categories/2147483647");
        Assert.Equal(HttpStatusCode.NotFound, missingGet.StatusCode);
        using var missingUpdate = await client.PutAsJsonAsync("/api/admin/categories/2147483647", new { Name = "Missing", Description = (string?)null });
        Assert.Equal(HttpStatusCode.NotFound, missingUpdate.StatusCode);

        using var publicClient = helpers.CreateStatelessHttpsClient();
        using var publicCategories = await publicClient.GetAsync("/api/categories");
        Assert.Equal(HttpStatusCode.OK, publicCategories.StatusCode);
        using var publicJson = JsonDocument.Parse(await publicCategories.Content.ReadAsStringAsync());
        var publicCategory = Assert.Single(publicJson.RootElement.EnumerateArray(), item => item.GetProperty("id").GetInt32() == createdId);
        Assert.Equal(new[] { "description", "id", "name", "slug" }, publicCategory.EnumerateObject()
            .Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(publicJson.RootElement.EnumerateArray(), item => item.GetProperty("id").GetInt32() == inactive.Id);
    }
}
