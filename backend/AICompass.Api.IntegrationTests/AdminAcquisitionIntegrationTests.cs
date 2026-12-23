using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AICompass.Api.Authorization;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using AICompass.Api.Services.Acquisition;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class AdminAcquisitionIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task AcquisitionEndpointsRequireAdminAndAcquirePendingToolsAcrossAllSources()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();

        var dnsSwitch = fixture.Factory!.Services.GetRequiredService<IntegrationTestDnsSwitch>();
        var transportSwitch = fixture.Factory.Services.GetRequiredService<IntegrationTestAcquisitionTransportSwitch>();
        var responses = new ConcurrentDictionary<string, Func<HttpResponseMessage>>(StringComparer.OrdinalIgnoreCase);

        dnsSwitch.OverrideResolver = _ => [IPAddress.Parse("93.184.216.34")];
        transportSwitch.OverrideHandler = request =>
        {
            var key = request.RequestUri!.AbsoluteUri;
            return responses.TryGetValue(key, out var factory)
                ? factory()
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        };

        try
        {
            // 1. Admin-only authorization: 401 anonymous, 403 User, 200 Admin
            using (var anon = await client.GetAsync("/api/admin/acquisition/sources"))
                Assert.Equal(HttpStatusCode.Unauthorized, anon.StatusCode);

            var regularUser = await helpers.CreateUserAsync(ApplicationRoles.User);
            var userToken = fixture.Factory.CreateAccessTokenForTests(regularUser, DateTimeOffset.UtcNow.AddMinutes(-1),
                DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);
            using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/admin/acquisition/jobs"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userToken);
                using var forbidden = await client.SendAsync(req);
                Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            }

            var admin = await helpers.CreateUserAsync(ApplicationRoles.Admin);
            var adminToken = fixture.Factory.CreateAccessTokenForTests(admin, DateTimeOffset.UtcNow.AddMinutes(-1),
                DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.Admin]);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

            var worker = fixture.Factory.Services.GetRequiredService<AcquisitionWorker>();
            var unique = Guid.NewGuid().ToString("N")[..8];

            // 2. Bulk URL submission -> 202 Accepted -> Pending AiTool + Duplicate discard + Failure isolation
            var bulkToolUrl = $"https://bulk-{unique}.example.com/app";
            var missingUrl = $"https://missing-{unique}.example.com/404";
            responses[bulkToolUrl] = () => HtmlResponse("""
                <html><head>
                  <title>Bulk Acquired Tool</title>
                  <meta name="description" content="Acquired via bulk submission." />
                </head><body></body></html>
                """);
            responses[missingUrl] = () => new HttpResponseMessage(HttpStatusCode.NotFound);

            using var bulkResp = await client.PostAsJsonAsync("/api/admin/acquisition/bulk-urls", new
            {
                Urls = new[] { bulkToolUrl, bulkToolUrl + "?utm_source=test", missingUrl },
            });
            Assert.Equal(HttpStatusCode.Accepted, bulkResp.StatusCode);
            using var bulkDoc = JsonDocument.Parse(await bulkResp.Content.ReadAsStringAsync());
            var bulkJobId = bulkDoc.RootElement.GetProperty("id").GetGuid();

            await worker.RunOnceAsync(CancellationToken.None);

            using (var jobDetailResp = await client.GetAsync($"/api/admin/acquisition/jobs/{bulkJobId}"))
            {
                Assert.Equal(HttpStatusCode.OK, jobDetailResp.StatusCode);
                using var detailDoc = JsonDocument.Parse(await jobDetailResp.Content.ReadAsStringAsync());
                var jobElem = detailDoc.RootElement.GetProperty("job");
                Assert.Equal("CompletedWithErrors", jobElem.GetProperty("status").GetString());
                Assert.Equal(1, jobElem.GetProperty("createdCount").GetInt32());
                Assert.Equal(1, jobElem.GetProperty("duplicateCount").GetInt32());
                Assert.Equal(1, jobElem.GetProperty("failedCount").GetInt32());
                Assert.Equal(3, detailDoc.RootElement.GetProperty("items").GetArrayLength());
            }

            // Verify Pending/unpublished state and exclusion from public API
            using (var scope = fixture.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
                var createdTool = await db.AiTools.SingleAsync(t => t.NormalizedOfficialUrl == bulkToolUrl);
                Assert.Equal(VerificationStatus.Pending, createdTool.VerificationStatus);
                Assert.Equal(ApprovalStatus.Pending, createdTool.ApprovalStatus);
                Assert.False(createdTool.IsPublished);
                Assert.Equal(AcquisitionMethod.AutomatedDiscovery, createdTool.AcquisitionMethod);
            }

            using (var publicResp = await client.GetAsync($"/api/tools?search={Uri.EscapeDataString("Bulk Acquired Tool")}"))
            {
                Assert.Equal(HttpStatusCode.OK, publicResp.StatusCode);
                var publicJson = await publicResp.Content.ReadAsStringAsync();
                Assert.DoesNotContain(bulkToolUrl, publicJson, StringComparison.OrdinalIgnoreCase);
            }

            // 3. RSS Feed acquisition + Source Update (PUT)
            var rssUrl = $"https://feeds-{unique}.example.com/ai.xml";
            var rssItemUrl = $"https://rss-tool-{unique}.example.com/app";
            responses[rssUrl] = () => XmlResponse($"""
                <rss version="2.0"><channel><item>
                  <title>RssTool {unique}</title>
                  <link>{rssItemUrl}</link>
                  <guid>rss-{unique}</guid>
                  <description>Discovered via RSS feed.</description>
                </item></channel></rss>
                """, "application/rss+xml");
            responses[rssItemUrl] = () => HtmlResponse($"""
                <html><head>
                  <title>RssTool {unique}</title>
                  <meta name="description" content="Discovered via RSS feed." />
                </head><body></body></html>
                """);

            using var createRssResp = await client.PostAsJsonAsync("/api/admin/acquisition/sources", new
            {
                Name = $"RSS Source {unique}",
                SourceType = "Rss",
                BaseUrl = rssUrl,
                IsActive = true,
                IsScheduled = false,
            });
            Assert.Equal(HttpStatusCode.Created, createRssResp.StatusCode);
            using var rssSourceDoc = JsonDocument.Parse(await createRssResp.Content.ReadAsStringAsync());
            var rssSourceId = rssSourceDoc.RootElement.GetProperty("id").GetInt32();

            using var updateRssResp = await client.PutAsJsonAsync($"/api/admin/acquisition/sources/{rssSourceId}", new
            {
                Name = $"RSS Source Updated {unique}",
                SourceType = "Rss",
                BaseUrl = rssUrl,
                IsActive = true,
                IsScheduled = false,
            });
            Assert.Equal(HttpStatusCode.OK, updateRssResp.StatusCode);

            using var runRssResp = await client.PostAsync($"/api/admin/acquisition/sources/{rssSourceId}/run", null);
            Assert.Equal(HttpStatusCode.Accepted, runRssResp.StatusCode);
            await worker.RunOnceAsync(CancellationToken.None);

            // 4. Sitemap acquisition
            var sitemapUrl = $"https://sitemap-{unique}.example.com/sitemap.xml";
            var sitemapToolUrl = $"https://sm-tool-{unique}.example.com/app";
            responses[sitemapUrl] = () => XmlResponse($"""
                <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
                  <url><loc>{sitemapToolUrl}</loc></url>
                </urlset>
                """, "application/xml");
            responses[sitemapToolUrl] = () => HtmlResponse($"""
                <html><head>
                  <title>SitemapTool {unique}</title>
                  <meta name="description" content="Discovered via sitemap." />
                </head><body></body></html>
                """);

            using var createSmResp = await client.PostAsJsonAsync("/api/admin/acquisition/sources", new
            {
                Name = $"Sitemap Source {unique}",
                SourceType = "Sitemap",
                BaseUrl = sitemapUrl,
                IsActive = true,
                IsScheduled = false,
            });
            Assert.Equal(HttpStatusCode.Created, createSmResp.StatusCode);
            using var smDoc = JsonDocument.Parse(await createSmResp.Content.ReadAsStringAsync());
            var smSourceId = smDoc.RootElement.GetProperty("id").GetInt32();

            using var runSmResp = await client.PostAsync($"/api/admin/acquisition/sources/{smSourceId}/run", null);
            Assert.Equal(HttpStatusCode.Accepted, runSmResp.StatusCode);
            await worker.RunOnceAsync(CancellationToken.None);

            // 5. GitHub JSON + TOML dataset acquisition (custom field mapping + scheduled execution)
            var ghJsonUrl = $"https://raw.githubusercontent.com/testorg/json-{unique}/main/tools.json";
            var ghJsonToolUrl = $"https://gh-json-{unique}.example.com/app";
            responses[ghJsonUrl] = () => JsonResponse(JsonSerializer.Serialize(new
            {
                items = new[]
                {
                    new
                    {
                        uid = $"gh-json-{unique}",
                        toolName = $"GH JSON Tool {unique}",
                        homepage = ghJsonToolUrl,
                        summary = "Imported from GitHub JSON with custom mapping.",
                    },
                },
            }));

            using var createGhJsonResp = await client.PostAsJsonAsync("/api/admin/acquisition/sources", new
            {
                Name = $"GitHub JSON {unique}",
                SourceType = "GitHubDataset",
                BaseUrl = $"https://github.com/testorg/json-{unique}",
                IsActive = true,
                IsScheduled = true,
                ScheduleIntervalMinutes = 60,
                ConfigurationJson = JsonSerializer.Serialize(new
                {
                    owner = "testorg",
                    repository = $"json-{unique}",
                    filePath = "tools.json",
                    branchOrRef = "main",
                    format = "json",
                    retrievalMethod = "raw",
                    itemsPath = "items",
                    fieldMapping = new
                    {
                        name = "toolName",
                        officialUrl = "homepage",
                        shortDescription = "summary",
                        externalReferenceId = "uid",
                    },
                }),
            });
            Assert.Equal(HttpStatusCode.Created, createGhJsonResp.StatusCode);

            var ghTomlUrl = $"https://raw.githubusercontent.com/testorg/toml-{unique}/main/tools.toml";
            var ghTomlToolUrl = $"https://gh-toml-{unique}.example.com/app";
            responses[ghTomlUrl] = () => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($"""
                    [[tools]]
                    id = "gh-toml-{unique}"
                    name = "GH TOML Tool {unique}"
                    officialUrl = "{ghTomlToolUrl}"
                    description = "Imported from GitHub TOML."
                    """, Encoding.UTF8, "text/plain"),
            };

            using var createGhTomlResp = await client.PostAsJsonAsync("/api/admin/acquisition/sources", new
            {
                Name = $"GitHub TOML {unique}",
                SourceType = "GitHubDataset",
                BaseUrl = $"https://github.com/testorg/toml-{unique}",
                IsActive = true,
                IsScheduled = false,
                ConfigurationJson = JsonSerializer.Serialize(new
                {
                    owner = "testorg",
                    repository = $"toml-{unique}",
                    filePath = "tools.toml",
                    branchOrRef = "main",
                    format = "toml",
                    retrievalMethod = "raw",
                }),
            });
            Assert.Equal(HttpStatusCode.Created, createGhTomlResp.StatusCode);
            using var tomlDoc = JsonDocument.Parse(await createGhTomlResp.Content.ReadAsStringAsync());
            var tomlSourceId = tomlDoc.RootElement.GetProperty("id").GetInt32();

            using var runTomlResp = await client.PostAsync($"/api/admin/acquisition/sources/{tomlSourceId}/run", null);
            Assert.Equal(HttpStatusCode.Accepted, runTomlResp.StatusCode);

            // Worker materializes the scheduled GitHub JSON job AND runs the manual GitHub TOML job
            await worker.RunOnceAsync(CancellationToken.None);

            // Verify all 4 source-acquired tools exist as Pending & unpublished
            using (var scope = fixture.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
                var urls = new[] { rssItemUrl, sitemapToolUrl, ghJsonToolUrl, ghTomlToolUrl };
                var acquired = await db.AiTools.Where(t => urls.Contains(t.NormalizedOfficialUrl!)).ToListAsync();
                Assert.Equal(4, acquired.Count);
                Assert.All(acquired, tool =>
                {
                    Assert.Equal(VerificationStatus.Pending, tool.VerificationStatus);
                    Assert.Equal(ApprovalStatus.Pending, tool.ApprovalStatus);
                    Assert.False(tool.IsPublished);
                });
            }

            // 6. Database-level duplicate concurrency protection (UX_AiTools_NormalizedOfficialUrl)
            using (var scope = fixture.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
                var duplicateDetector = scope.ServiceProvider.GetRequiredService<IToolDuplicateDetector>();
                db.AiTools.Add(new AiTool
                {
                    Name = "Concurrent Dup",
                    Slug = $"concurrent-dup-{unique}",
                    ShortDescription = "Should collide on NormalizedOfficialUrl.",
                    OfficialUrl = bulkToolUrl,
                    NormalizedOfficialUrl = bulkToolUrl,
                    AcquisitionMethod = AcquisitionMethod.AutomatedDiscovery,
                    VerificationStatus = VerificationStatus.Pending,
                    ApprovalStatus = ApprovalStatus.Pending,
                    IsPublished = false,
                });

                var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
                Assert.True(duplicateDetector.IsDuplicateConstraintViolation(ex));
            }

            // 7. Lease recovery for abandoned Processing job
            var abandonedJobId = Guid.NewGuid();
            var abandonedToolUrl = $"https://recovered-{unique}.example.com/app";
            responses[abandonedToolUrl] = () => HtmlResponse($"""
                <html><head>
                  <title>Recovered Tool {unique}</title>
                  <meta name="description" content="Recovered after lease expiry." />
                </head><body></body></html>
                """);

            using (var scope = fixture.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
                db.AcquisitionJobs.Add(new AcquisitionJob
                {
                    Id = abandonedJobId,
                    JobType = AcquisitionJobType.BulkUrls,
                    TriggerType = AcquisitionTriggerType.Manual,
                    Status = AcquisitionJobStatus.Processing,
                    ClaimId = Guid.NewGuid(),
                    ProcessingStartedAt = DateTimeOffset.UtcNow.AddMinutes(-30),
                    AttemptCount = 1,
                    NextAttemptAt = DateTimeOffset.UtcNow.AddMinutes(-30),
                    PayloadJson = JsonSerializer.Serialize(new { Urls = new[] { abandonedToolUrl } }),
                    CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-31),
                });
                await db.SaveChangesAsync();
            }

            await worker.RunOnceAsync(CancellationToken.None);

            using (var recoveredResp = await client.GetAsync($"/api/admin/acquisition/jobs/{abandonedJobId}"))
            {
                Assert.Equal(HttpStatusCode.OK, recoveredResp.StatusCode);
                using var recDoc = JsonDocument.Parse(await recoveredResp.Content.ReadAsStringAsync());
                Assert.Equal("Completed", recDoc.RootElement.GetProperty("job").GetProperty("status").GetString());
                Assert.Equal(1, recDoc.RootElement.GetProperty("job").GetProperty("createdCount").GetInt32());
            }

            // 8. Job cancellation
            using var cancelBulkResp = await client.PostAsJsonAsync("/api/admin/acquisition/bulk-urls", new
            {
                Urls = new[] { $"https://cancel-{unique}.example.com" },
            });
            Assert.Equal(HttpStatusCode.Accepted, cancelBulkResp.StatusCode);
            using var cancelBulkDoc = JsonDocument.Parse(await cancelBulkResp.Content.ReadAsStringAsync());
            var cancelJobId = cancelBulkDoc.RootElement.GetProperty("id").GetGuid();

            using var cancelResp = await client.PostAsync($"/api/admin/acquisition/jobs/{cancelJobId}/cancel", null);
            Assert.Equal(HttpStatusCode.OK, cancelResp.StatusCode);
            using var cancelledDoc = JsonDocument.Parse(await cancelResp.Content.ReadAsStringAsync());
            Assert.Equal("Cancelled", cancelledDoc.RootElement.GetProperty("status").GetString());
        }
        finally
        {
            dnsSwitch.OverrideResolver = null;
            transportSwitch.OverrideHandler = null;
        }
    }

    private static HttpResponseMessage HtmlResponse(string html) =>
        new(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, "text/html") };

    private static HttpResponseMessage XmlResponse(string xml, string mediaType) =>
        new(HttpStatusCode.OK) { Content = new StringContent(xml, Encoding.UTF8, mediaType) };

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}
