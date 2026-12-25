using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AICompass.Api.Authorization;
using AICompass.Api.Contracts;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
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
        Assert.Equal(HttpStatusCode.Conflict, duplicateUrl.StatusCode);

        var secondUrl = $"https://copy-{Guid.NewGuid():N}.integration.test/tool";
        using var secondTool = await client.PostAsJsonAsync("/api/admin/tools", new
        {
            Name = marker + " Copy", payload.ShortDescription, payload.Description,
            OfficialUrl = secondUrl, payload.LogoUrl, payload.CategoryId,
        });
        Assert.Equal(HttpStatusCode.Created, secondTool.StatusCode);
        using var secondJson = JsonDocument.Parse(await secondTool.Content.ReadAsStringAsync());
        Assert.NotEqual(slug, secondJson.RootElement.GetProperty("slug").GetString());
        Assert.Equal(secondUrl, secondJson.RootElement.GetProperty("officialUrl").GetString());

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

    [Fact]
    public async Task AdminCanFilterByAcquisitionMethodAndSourceSortByCreatedAtSearchExtendedFieldsAndInspectProvenance()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();

        var admin = await helpers.CreateUserAsync(ApplicationRoles.Admin);
        var adminToken = fixture.Factory!.CreateAccessTokenForTests(admin, DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.Admin]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var marker = Guid.NewGuid().ToString("N")[..10];
        var baseTime = DateTimeOffset.UtcNow.AddMinutes(-10);

        int sourceAId;
        int sourceBId;
        int manualToolId;
        int acquiredToolAId;
        int acquiredToolBId;
        Guid originatingJobId;

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();

            var sourceA = new ToolSource
            {
                Name = $"Source A {marker}",
                SourceType = ToolSourceType.Rss,
                BaseUrl = $"https://source-a-{marker}.example.com/feed.xml",
                IsActive = true,
            };
            var sourceB = new ToolSource
            {
                Name = $"Source B {marker}",
                SourceType = ToolSourceType.Sitemap,
                BaseUrl = $"https://source-b-{marker}.example.com/sitemap.xml",
                IsActive = true,
            };
            db.ToolSources.AddRange(sourceA, sourceB);
            await db.SaveChangesAsync();

            sourceAId = sourceA.Id;
            sourceBId = sourceB.Id;

            var manualTool = new AiTool
            {
                Name = $"Beta Manual {marker}",
                Slug = $"beta-manual-{marker}",
                ShortDescription = $"Manual short {marker}",
                OfficialUrl = $"https://manual-{marker}.example.com/app",
                AcquisitionMethod = AcquisitionMethod.Manual,
                VerificationStatus = VerificationStatus.Pending,
                ApprovalStatus = ApprovalStatus.Pending,
                IsPublished = false,
                CreatedAt = baseTime,
            };

            var acquiredToolA = new AiTool
            {
                Name = $"Alpha Acquired {marker}",
                Slug = $"alpha-acquired-{marker}",
                ShortDescription = "First automated candidate.",
                OfficialUrl = $"https://alpha-{marker}.example.com/tool",
                NormalizedOfficialUrl = $"https://alpha-{marker}.example.com/tool",
                SourceId = sourceAId,
                SourceUrl = $"https://source-a-{marker}.example.com/items/1",
                ExternalReferenceId = $"ext-alpha-{marker}",
                AcquisitionMethod = AcquisitionMethod.AutomatedDiscovery,
                VerificationStatus = VerificationStatus.Pending,
                ApprovalStatus = ApprovalStatus.Pending,
                IsPublished = false,
                CreatedAt = baseTime.AddMinutes(2),
            };

            var acquiredToolB = new AiTool
            {
                Name = $"Gamma Acquired {marker}",
                Slug = $"gamma-acquired-{marker}",
                ShortDescription = $"Unique summary token {marker}",
                OfficialUrl = $"https://gamma-url-{marker}.example.com/product",
                NormalizedOfficialUrl = $"https://gamma-url-{marker}.example.com/product",
                SourceId = sourceBId,
                SourceUrl = $"https://source-b-{marker}.example.com/items/2",
                ExternalReferenceId = $"ext-gamma-{marker}",
                AcquisitionMethod = AcquisitionMethod.AutomatedDiscovery,
                VerificationStatus = VerificationStatus.Pending,
                ApprovalStatus = ApprovalStatus.Pending,
                IsPublished = false,
                CreatedAt = baseTime.AddMinutes(5),
            };

            db.AiTools.AddRange(manualTool, acquiredToolA, acquiredToolB);
            await db.SaveChangesAsync();

            manualToolId = manualTool.Id;
            acquiredToolAId = acquiredToolA.Id;
            acquiredToolBId = acquiredToolB.Id;

            var job = new AcquisitionJob
            {
                Id = Guid.NewGuid(),
                SourceId = sourceAId,
                JobType = AcquisitionJobType.RssFeed,
                TriggerType = AcquisitionTriggerType.Manual,
                Status = AcquisitionJobStatus.Completed,
                NextAttemptAt = baseTime,
                CreatedAt = baseTime.AddMinutes(1),
                CompletedAt = baseTime.AddMinutes(2),
            };
            var duplicateJob = new AcquisitionJob
            {
                Id = Guid.NewGuid(),
                SourceId = sourceAId,
                JobType = AcquisitionJobType.RssFeed,
                TriggerType = AcquisitionTriggerType.Manual,
                Status = AcquisitionJobStatus.Completed,
                NextAttemptAt = baseTime.AddMinutes(3),
                CreatedAt = baseTime.AddMinutes(3),
                CompletedAt = baseTime.AddMinutes(4),
            };
            db.AcquisitionJobs.AddRange(job, duplicateJob);
            await db.SaveChangesAsync();

            originatingJobId = job.Id;

            db.AcquisitionJobItems.AddRange(
                new AcquisitionJobItem
                {
                    AcquisitionJobId = job.Id,
                    RawUrl = $"https://alpha-{marker}.example.com/tool?utm_source=rss",
                    NormalizedUrl = $"https://alpha-{marker}.example.com/tool",
                    ExternalReferenceId = $"ext-alpha-{marker}",
                    Outcome = AcquisitionItemOutcome.Created,
                    AiToolId = acquiredToolAId,
                    Message = "Candidate saved as pending review.",
                    CreatedAt = baseTime.AddMinutes(2),
                    ProcessedAt = baseTime.AddMinutes(2),
                },
                new AcquisitionJobItem
                {
                    AcquisitionJobId = duplicateJob.Id,
                    RawUrl = $"https://alpha-{marker}.example.com/tool?ref=dup",
                    NormalizedUrl = $"https://alpha-{marker}.example.com/tool",
                    Outcome = AcquisitionItemOutcome.Duplicate,
                    AiToolId = acquiredToolAId,
                    ErrorCode = "DUPLICATE_TOOL",
                    Message = "Duplicate tool.",
                    CreatedAt = baseTime.AddMinutes(4),
                    ProcessedAt = baseTime.AddMinutes(4),
                });
            await db.SaveChangesAsync();
        }

        // 1. AcquisitionMethod filtering
        var automatedList = await client.GetFromJsonAsync<PagedResponse<AdminAiToolDto>>(
            $"/api/admin/tools?search={Uri.EscapeDataString(marker)}&acquisitionMethod=AutomatedDiscovery");
        Assert.NotNull(automatedList);
        Assert.Equal(2, automatedList.TotalCount);
        Assert.All(automatedList.Items, item => Assert.Equal("AutomatedDiscovery", item.AcquisitionMethod));

        var manualList = await client.GetFromJsonAsync<PagedResponse<AdminAiToolDto>>(
            $"/api/admin/tools?search={Uri.EscapeDataString(marker)}&acquisitionMethod=Manual");
        Assert.NotNull(manualList);
        Assert.Equal(1, manualList.TotalCount);
        Assert.Equal(manualToolId, manualList.Items[0].Id);

        // 2. SourceId filtering
        var sourceAList = await client.GetFromJsonAsync<PagedResponse<AdminAiToolDto>>(
            $"/api/admin/tools?sourceId={sourceAId}");
        Assert.NotNull(sourceAList);
        Assert.Single(sourceAList.Items);
        Assert.Equal(acquiredToolAId, sourceAList.Items[0].Id);

        // 3. Default sorting (name asc) and pagination compatibility
        var defaultSorted = await client.GetFromJsonAsync<PagedResponse<AdminAiToolDto>>(
            $"/api/admin/tools?search={Uri.EscapeDataString(marker)}&page=1&pageSize=2");
        Assert.NotNull(defaultSorted);
        Assert.Equal(3, defaultSorted.TotalCount);
        Assert.Equal(2, defaultSorted.TotalPages);
        Assert.Equal([acquiredToolAId, manualToolId], defaultSorted.Items.Select(i => i.Id).ToArray());

        // 4. CreatedAt descending sorting
        var newestFirst = await client.GetFromJsonAsync<PagedResponse<AdminAiToolDto>>(
            $"/api/admin/tools?search={Uri.EscapeDataString(marker)}&sortBy=createdAt&sortDirection=desc");
        Assert.NotNull(newestFirst);
        Assert.Equal([acquiredToolBId, acquiredToolAId, manualToolId], newestFirst.Items.Select(i => i.Id).ToArray());

        // 5. Invalid sort validation returns 400
        using var invalidSort = await client.GetAsync("/api/admin/tools?sortBy=invalid&sortDirection=sideways");
        Assert.Equal(HttpStatusCode.BadRequest, invalidSort.StatusCode);

        // 6. Extended search across OfficialUrl, ShortDescription, and ExternalReferenceId
        var byUrl = await client.GetFromJsonAsync<PagedResponse<AdminAiToolDto>>(
            $"/api/admin/tools?search={Uri.EscapeDataString($"gamma-url-{marker}")}");
        Assert.NotNull(byUrl);
        Assert.Single(byUrl.Items);
        Assert.Equal(acquiredToolBId, byUrl.Items[0].Id);

        var byShortDesc = await client.GetFromJsonAsync<PagedResponse<AdminAiToolDto>>(
            $"/api/admin/tools?search={Uri.EscapeDataString($"Unique summary token {marker}")}");
        Assert.NotNull(byShortDesc);
        Assert.Single(byShortDesc.Items);
        Assert.Equal(acquiredToolBId, byShortDesc.Items[0].Id);

        var byExternalRef = await client.GetFromJsonAsync<PagedResponse<AdminAiToolDto>>(
            $"/api/admin/tools?search={Uri.EscapeDataString($"ext-alpha-{marker}")}");
        Assert.NotNull(byExternalRef);
        Assert.Single(byExternalRef.Items);
        Assert.Equal(acquiredToolAId, byExternalRef.Items[0].Id);

        // 7. Provenance on GET /api/admin/tools/{id} for acquired tool (originating Created item, not Duplicate)
        var acquiredDetail = await client.GetFromJsonAsync<AdminAiToolDetailDto>($"/api/admin/tools/{acquiredToolAId}");
        Assert.NotNull(acquiredDetail);
        Assert.Equal($"https://alpha-{marker}.example.com/tool", acquiredDetail.NormalizedOfficialUrl);
        Assert.NotNull(acquiredDetail.AcquisitionProvenance);
        Assert.Equal(originatingJobId, acquiredDetail.AcquisitionProvenance.JobId);
        Assert.Equal($"https://alpha-{marker}.example.com/tool?utm_source=rss", acquiredDetail.AcquisitionProvenance.RawUrl);
        Assert.NotNull(acquiredDetail.AcquisitionProvenance.ProcessedAt);
        Assert.Equal("Candidate saved as pending review.", acquiredDetail.AcquisitionProvenance.Message);

        // 8. Missing provenance for manual tool
        var manualDetail = await client.GetFromJsonAsync<AdminAiToolDetailDto>($"/api/admin/tools/{manualToolId}");
        Assert.NotNull(manualDetail);
        Assert.Null(manualDetail.NormalizedOfficialUrl);
        Assert.Null(manualDetail.AcquisitionProvenance);
    }
}
