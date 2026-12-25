using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AICompass.Api.Authorization;
using AICompass.Api.Controllers;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class GroupBCorrectnessIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task ToolsController_GetBySlug_TrimsWhitespace_AndPreservesNormalLookup()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var unique = Guid.NewGuid().ToString("N")[..8];
        var slug = $"trimmed-tool-{unique}";

        await using (var scope = fixture.Factory!.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            db.AiTools.Add(new AiTool
            {
                Name = $"Trimmed Tool {unique}",
                Slug = slug,
                ShortDescription = "Public tool for slug trim test.",
                OfficialUrl = $"https://trim-{unique}.example.test",
                NormalizedOfficialUrl = $"https://trim-{unique}.example.test",
                VerificationStatus = VerificationStatus.Verified,
                ApprovalStatus = ApprovalStatus.Approved,
                IsPublished = true,
                PublishedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        using var client = helpers.CreateStatelessHttpsClient();

        using var normalResp = await client.GetAsync($"/api/tools/{slug}");
        Assert.Equal(HttpStatusCode.OK, normalResp.StatusCode);

        using var paddedResp = await client.GetAsync($"/api/tools/{Uri.EscapeDataString($"  {slug}  ")}");
        Assert.Equal(HttpStatusCode.OK, paddedResp.StatusCode);
        using var doc = JsonDocument.Parse(await paddedResp.Content.ReadAsStringAsync());
        Assert.Equal(slug, doc.RootElement.GetProperty("slug").GetString());
    }

    [Fact]
    public async Task PreferencesController_Update_RejectsNonPositiveIds_AndAcceptsValidIds()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var unique = Guid.NewGuid().ToString("N")[..8];
        int activeCategoryId;
        int validUseCaseId;
        await using (var scope = fixture.Factory!.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            var category = new Category
            {
                Name = $"Pref Cat {unique}",
                Slug = $"pref-cat-{unique}",
                IsActive = true,
            };
            db.Categories.Add(category);
            await db.SaveChangesAsync();
            activeCategoryId = category.Id;
            validUseCaseId = await db.UseCases.Select(u => u.Id).FirstAsync();
        }

        var user = await helpers.CreateUserAsync(ApplicationRoles.User);
        var token = fixture.Factory.CreateAccessTokenForTests(
            user, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);

        using var client = helpers.CreateStatelessHttpsClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Mixed valid + non-positive IDs -> 400 BadRequest
        using (var mixedResp = await client.PutAsJsonAsync("/api/preferences", new
        {
            CategoryIds = new[] { activeCategoryId, 0, -3 },
            UseCaseIds = new[] { validUseCaseId },
        }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, mixedResp.StatusCode);
        }

        // All-invalid non-positive IDs -> 400 BadRequest
        using (var allInvalidResp = await client.PutAsJsonAsync("/api/preferences", new
        {
            CategoryIds = new[] { 0 },
            UseCaseIds = new[] { -1 },
        }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, allInvalidResp.StatusCode);
        }

        // Valid positive IDs -> 200 OK
        using (var validResp = await client.PutAsJsonAsync("/api/preferences", new
        {
            CategoryIds = new[] { activeCategoryId },
            UseCaseIds = new[] { validUseCaseId },
        }))
        {
            Assert.Equal(HttpStatusCode.OK, validResp.StatusCode);
        }
    }

    [Fact]
    public async Task AdminController_UpdateCategory_ReturnsConflict_WhenDbUpdateConcurrencyExceptionOccurs()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var unique = Guid.NewGuid().ToString("N")[..8];
        int categoryId;
        await using (var setupScope = fixture.Factory!.Services.CreateAsyncScope())
        {
            var setupDb = setupScope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            var category = new Category
            {
                Name = $"Conc Cat {unique}",
                Slug = $"conc-cat-{unique}",
                IsActive = true,
            };
            setupDb.Categories.Add(category);
            await setupDb.SaveChangesAsync();
            categoryId = category.Id;
        }

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var controllerDb = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
        var deletedOnce = false;
        controllerDb.SavingChanges += (_, _) =>
        {
            if (deletedOnce) return;
            deletedOnce = true;
            using var deleterScope = fixture.Factory.Services.CreateScope();
            var deleterDb = deleterScope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            deleterDb.Categories.Where(c => c.Id == categoryId).ExecuteDelete();
        };

        var controller = new AdminController(
            controllerDb,
            scope.ServiceProvider.GetRequiredService<AICompass.Api.Services.Acquisition.IUrlNormalizer>(),
            scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<AdminController>>());

        var result = await controller.UpdateCategory(
            categoryId,
            new AICompass.Api.Contracts.AdminCategoryRequest
            {
                Name = $"Updated {unique}",
                Description = "Concurrent update test",
            },
            CancellationToken.None);

        var conflict = Assert.IsType<Microsoft.AspNetCore.Mvc.ConflictObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
    }
}
