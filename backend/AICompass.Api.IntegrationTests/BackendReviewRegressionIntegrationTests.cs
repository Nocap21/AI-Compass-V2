using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AICompass.Api.Authorization;
using AICompass.Api.Contracts;
using AICompass.Api.Controllers;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class BackendReviewRegressionIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task Health_LivenessAndReadiness_ReturnExpectedResponses()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        using var client = helpers.CreateStatelessHttpsClient();

        using var liveResponse = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, liveResponse.StatusCode);
        var liveBody = await liveResponse.Content.ReadFromJsonAsync<HealthResponse>();
        Assert.NotNull(liveBody);
        Assert.Equal("Healthy", liveBody.Status);

        using var readyResponse = await client.GetAsync("/api/health/ready");
        Assert.Equal(HttpStatusCode.OK, readyResponse.StatusCode);
        var readyBody = await readyResponse.Content.ReadFromJsonAsync<HealthResponse>();
        Assert.NotNull(readyBody);
        Assert.Equal("Ready", readyBody.Status);
    }

    [Fact]
    public async Task Tools_GetAll_ValidatesBoundsSortingAndCategoryFilter()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var catA = new Category { Name = $"CatA-{Guid.NewGuid():N}", Slug = $"cat-a-{Guid.NewGuid():N}", IsActive = true };
        var catB = new Category { Name = $"CatB-{Guid.NewGuid():N}", Slug = $"cat-b-{Guid.NewGuid():N}", IsActive = true };
        await using (var scope = fixture.Factory!.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            db.Categories.AddRange(catA, catB);
            await db.SaveChangesAsync();

            db.AiTools.AddRange(
                new AiTool
                {
                    Name = $"ToolA-{Guid.NewGuid():N}",
                    Slug = $"tool-a-{Guid.NewGuid():N}",
                    ShortDescription = "Tool in category A.",
                    OfficialUrl = "https://example.test/a",
                    CategoryId = catA.Id,
                    VerificationStatus = VerificationStatus.Verified,
                    ApprovalStatus = ApprovalStatus.Approved,
                    IsPublished = true,
                    PublishedAt = DateTimeOffset.UtcNow,
                },
                new AiTool
                {
                    Name = $"ToolB-{Guid.NewGuid():N}",
                    Slug = $"tool-b-{Guid.NewGuid():N}",
                    ShortDescription = "Tool in category B.",
                    OfficialUrl = "https://example.test/b",
                    CategoryId = catB.Id,
                    VerificationStatus = VerificationStatus.Verified,
                    ApprovalStatus = ApprovalStatus.Approved,
                    IsPublished = true,
                    PublishedAt = DateTimeOffset.UtcNow,
                });
            await db.SaveChangesAsync();
        }

        using var client = helpers.CreateStatelessHttpsClient();

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/tools?page=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/tools?pageSize=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/tools?pageSize=101")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/tools?sortBy=unknown")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/tools?sortDirection=sideways")).StatusCode);

        using var filteredResponse = await client.GetAsync($"/api/tools?categoryId={catA.Id}");
        Assert.Equal(HttpStatusCode.OK, filteredResponse.StatusCode);
        var paged = await filteredResponse.Content.ReadFromJsonAsync<PagedResponse<PublicAiToolListItemDto>>();
        Assert.NotNull(paged);
        Assert.Single(paged.Items);
        Assert.Equal(catA.Id, paged.Items[0].Category?.Id);
    }

    [Fact]
    public async Task Admin_CategoryLookup_ToolValidation_AndLifecycleTransitions_WorkAsExpected()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var admin = await helpers.CreateUserAsync(ApplicationRoles.Admin);
        var adminToken = fixture.Factory!.CreateAccessTokenForTests(
            admin,
            DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddMinutes(5),
            roles: [ApplicationRoles.Admin]);

        using var client = helpers.CreateStatelessHttpsClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var category = new Category { Name = $"Lookup-{Guid.NewGuid():N}", Slug = $"lookup-{Guid.NewGuid():N}", IsActive = true };
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            db.Categories.Add(category);
            await db.SaveChangesAsync();
        }

        using var catFound = await client.GetAsync($"/api/admin/categories/{category.Id}");
        Assert.Equal(HttpStatusCode.OK, catFound.StatusCode);

        using var catMissing = await client.GetAsync("/api/admin/categories/99999999");
        Assert.Equal(HttpStatusCode.NotFound, catMissing.StatusCode);

        // Whitespace-only Name and embedded-credential OfficialUrl must both be rejected.
        using var invalidTool = await client.PostAsJsonAsync("/api/admin/tools", new
        {
            Name = "   ",
            ShortDescription = "Valid summary",
            OfficialUrl = "https://user:pass@example.test/tool",
            CategoryId = category.Id,
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidTool.StatusCode);

        // Create valid tool and exercise reject -> reopen verification -> verify -> reject -> reopen approval.
        using var created = await client.PostAsJsonAsync("/api/admin/tools", new
        {
            Name = $"Lifecycle-{Guid.NewGuid():N}",
            ShortDescription = "Valid summary",
            OfficialUrl = "https://example.test/tool",
            CategoryId = category.Id,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var tool = await created.Content.ReadFromJsonAsync<AdminAiToolDto>();
        Assert.NotNull(tool);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/admin/tools/{tool.Id}/verification/reject", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/admin/tools/{tool.Id}/verification/reopen", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/admin/tools/{tool.Id}/verification/verify", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/admin/tools/{tool.Id}/approval/reject", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/admin/tools/{tool.Id}/approval/reopen", null)).StatusCode);
    }

    [Fact]
    public async Task AdminAcquisition_SourcesAndJobsFiltering_AndErrorPaths_WorkAsExpected()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var admin = await helpers.CreateUserAsync(ApplicationRoles.Admin);
        var adminToken = fixture.Factory!.CreateAccessTokenForTests(
            admin,
            DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddMinutes(5),
            roles: [ApplicationRoles.Admin]);

        using var client = helpers.CreateStatelessHttpsClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var source = new ToolSource
        {
            Name = $"Src-{Guid.NewGuid():N}",
            SourceType = ToolSourceType.Rss,
            BaseUrl = "https://example.test/feed.xml",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        var completedJob = new AcquisitionJob
        {
            Id = Guid.NewGuid(),
            JobType = AcquisitionJobType.RssFeed,
            TriggerType = AcquisitionTriggerType.Manual,
            Status = AcquisitionJobStatus.Completed,
            NextAttemptAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow,
            CompletedAt = DateTimeOffset.UtcNow,
        };

        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            db.ToolSources.Add(source);
            await db.SaveChangesAsync();

            completedJob.SourceId = source.Id;
            db.AcquisitionJobs.Add(completedJob);
            await db.SaveChangesAsync();
        }

        using var sourcesResponse = await client.GetAsync("/api/admin/acquisition/sources");
        Assert.Equal(HttpStatusCode.OK, sourcesResponse.StatusCode);

        using var filteredJobs = await client.GetAsync(
            $"/api/admin/acquisition/jobs?status=Completed&jobType=RssFeed&sourceId={source.Id}&page=1&pageSize=1");
        Assert.Equal(HttpStatusCode.OK, filteredJobs.StatusCode);
        var jobsPage = await filteredJobs.Content.ReadFromJsonAsync<PagedResponse<AdminAcquisitionJobDto>>();
        Assert.NotNull(jobsPage);
        Assert.Single(jobsPage.Items);
        Assert.Equal(completedJob.Id, jobsPage.Items[0].Id);

        using var invalidSourceFilter = await client.GetAsync("/api/admin/acquisition/jobs?sourceId=0");
        Assert.Equal(HttpStatusCode.BadRequest, invalidSourceFilter.StatusCode);

        using var cancelUnknown = await client.PostAsync($"/api/admin/acquisition/jobs/{Guid.NewGuid()}/cancel", null);
        Assert.Equal(HttpStatusCode.NotFound, cancelUnknown.StatusCode);

        using var cancelCompleted = await client.PostAsync($"/api/admin/acquisition/jobs/{completedJob.Id}/cancel", null);
        Assert.Equal(HttpStatusCode.Conflict, cancelCompleted.StatusCode);
    }

    [Fact]
    public async Task AdminAcquisition_RunSource_PreventsDuplicateActiveJobsUnderConcurrency()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var admin = await helpers.CreateUserAsync(ApplicationRoles.Admin);
        var adminToken = fixture.Factory!.CreateAccessTokenForTests(
            admin,
            DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddMinutes(5),
            roles: [ApplicationRoles.Admin]);

        var source = new ToolSource
        {
            Name = $"ConcurrentSrc-{Guid.NewGuid():N}",
            SourceType = ToolSourceType.Rss,
            BaseUrl = "https://example.test/concurrent.xml",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        await using (var scope = fixture.Factory!.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            db.ToolSources.Add(source);
            await db.SaveChangesAsync();
        }

        using var client = helpers.CreateStatelessHttpsClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tasks = Enumerable.Range(0, 4)
            .Select(_ => client.PostAsync($"/api/admin/acquisition/sources/{source.Id}/run", null))
            .ToArray();
        var responses = await Task.WhenAll(tasks);

        try
        {
            var acceptedCount = responses.Count(r => r.StatusCode == HttpStatusCode.Accepted);
            var conflictCount = responses.Count(r => r.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal(1, acceptedCount);
            Assert.Equal(3, conflictCount);
        }
        finally
        {
            foreach (var r in responses) r.Dispose();
        }

        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            var activeCount = await db.AcquisitionJobs.CountAsync(j =>
                j.SourceId == source.Id &&
                (j.Status == AcquisitionJobStatus.Pending || j.Status == AcquisitionJobStatus.Processing));
            Assert.Equal(1, activeCount);
        }
    }

    [Fact]
    public async Task BookmarksAndPreferences_EnforceRawCollectionBounds_AndClearHistory()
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

        var duplicateSlugs = Enumerable.Repeat("same-slug", 201).ToArray();
        using var importTooMany = await client.PostAsJsonAsync("/api/bookmarks/import", new { Slugs = duplicateSlugs });
        Assert.Equal(HttpStatusCode.BadRequest, importTooMany.StatusCode);

        var tooManyCategories = Enumerable.Range(1, 101).ToArray();
        using var prefsTooMany = await client.PutAsJsonAsync("/api/preferences", new
        {
            CategoryIds = tooManyCategories,
            UseCaseIds = new[] { 1 },
        });
        Assert.Equal(HttpStatusCode.BadRequest, prefsTooMany.StatusCode);

        using var clearHistory = await client.DeleteAsync("/api/preferences/browsing-history");
        Assert.Equal(HttpStatusCode.NoContent, clearHistory.StatusCode);
    }

    [Fact]
    public async Task RateLimiting_ToolMatch_Returns429WhenLimitExceeded()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        using var rateLimitedFactory = new IntegrationTestApplicationFactory(
            fixture.Database,
            new Dictionary<string, string?> { ["RateLimiting:ToolMatchPermitLimit"] = "2" });
        rateLimitedFactory.StartHostWithIsolatedConfiguration();

        using var client = new HttpClient(rateLimitedFactory.Server.CreateHandler(), disposeHandler: true)
        {
            BaseAddress = new Uri("https://localhost"),
        };

        for (var i = 0; i < 2; i++)
        {
            using var ok = await client.PostAsJsonAsync("/api/tools/match", new { Query = "writing emails" });
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        using var throttled = await client.PostAsJsonAsync("/api/tools/match", new { Query = "writing emails" });
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
    }
}
