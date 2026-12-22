using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class AdminToolManagementIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task AdminCanCreateListFilterAndEditToolsWithoutChangingLifecycleOrPublicVisibility()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        using (var anonymous = await client.GetAsync("/api/admin/tools"))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var user = await helpers.CreateUserAsync(ApplicationRoles.User);
        var regularToken = fixture.Factory!.CreateAccessTokenForTests(user, DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);
        using (var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/tools"))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", regularToken);
            using var forbidden = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        var admin = await helpers.CreateUserAsync(ApplicationRoles.Admin);
        var adminToken = fixture.Factory.CreateAccessTokenForTests(admin, DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.Admin]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var category = new Category { Name = $"Admin tools {Guid.NewGuid():N}", Slug = $"admin-tools-{Guid.NewGuid():N}", IsActive = true };
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            db.Categories.Add(category);
            await db.SaveChangesAsync();
        }

        var marker = $"Admin managed {Guid.NewGuid():N}";
        var payload = new
        {
            Name = marker,
            ShortDescription = "Created by administrator.",
            Description = "Initial description.",
            OfficialUrl = "https://duplicate-url.integration.test/tool",
            LogoUrl = (string?)null,
            CategoryId = category.Id,
        };
        using var created = await client.PostAsJsonAsync("/api/admin/tools", payload);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var createdJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var toolId = createdJson.RootElement.GetProperty("id").GetInt32();
        var slug = createdJson.RootElement.GetProperty("slug").GetString()!;
        Assert.Equal("Pending", createdJson.RootElement.GetProperty("verificationStatus").GetString());
        Assert.Equal("Pending", createdJson.RootElement.GetProperty("approvalStatus").GetString());
        Assert.False(createdJson.RootElement.GetProperty("isPublished").GetBoolean());

        using var duplicateUrl = await client.PostAsJsonAsync("/api/admin/tools", new
        {
            Name = marker + " Copy", payload.ShortDescription, payload.Description,
            payload.OfficialUrl, payload.LogoUrl, payload.CategoryId,
        });
        Assert.Equal(HttpStatusCode.Created, duplicateUrl.StatusCode);
        using var duplicateJson = JsonDocument.Parse(await duplicateUrl.Content.ReadAsStringAsync());
        Assert.NotEqual(slug, duplicateJson.RootElement.GetProperty("slug").GetString());
        Assert.Equal(payload.OfficialUrl, duplicateJson.RootElement.GetProperty("officialUrl").GetString());

        using var invalid = await client.PostAsJsonAsync("/api/admin/tools", new
        {
            Name = "Invalid URL tool", ShortDescription = "Bad URL", OfficialUrl = "javascript:alert(1)",
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        using var list = await client.GetAsync($"/api/admin/tools?search={Uri.EscapeDataString(marker)}&verificationStatus=Pending&approvalStatus=Pending&isPublished=false");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var listJson = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.Equal(2, listJson.RootElement.GetProperty("totalCount").GetInt32());

        using var update = await client.PutAsJsonAsync($"/api/admin/tools/{toolId}", new
        {
            Name = marker + " Updated", ShortDescription = "Updated description.", Description = (string?)null,
            OfficialUrl = "https://updated.integration.test/tool", LogoUrl = (string?)null, CategoryId = category.Id,
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        using var updatedJson = JsonDocument.Parse(await update.Content.ReadAsStringAsync());
        Assert.Equal("Pending", updatedJson.RootElement.GetProperty("verificationStatus").GetString());
        Assert.Equal("Pending", updatedJson.RootElement.GetProperty("approvalStatus").GetString());
        Assert.False(updatedJson.RootElement.GetProperty("isPublished").GetBoolean());

        using var publicSearch = await client.GetAsync($"/api/tools?search={Uri.EscapeDataString(marker)}");
        using var publicJson = JsonDocument.Parse(await publicSearch.Content.ReadAsStringAsync());
        Assert.Equal(0, publicJson.RootElement.GetProperty("totalCount").GetInt32());
        using var publicDetail = await client.GetAsync($"/api/tools/{slug}");
        Assert.Equal(HttpStatusCode.NotFound, publicDetail.StatusCode);
    }
}
