using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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
public sealed class Part3EAdminAcquisitionIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task ScheduledFailures_ApplyBoundedExponentialBackoff_ResetOnRecovery_AndPreserveAdminScheduleEdits()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var dnsSwitch = fixture.Factory!.Services.GetRequiredService<IntegrationTestDnsSwitch>();
        var transportSwitch = fixture.Factory.Services.GetRequiredService<IntegrationTestAcquisitionTransportSwitch>();
        var returnSuccess = false;

        dnsSwitch.OverrideResolver = _ => [IPAddress.Parse("93.184.216.34")];
        transportSwitch.OverrideHandler = _ =>
        {
            if (!returnSuccess)
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """<?xml version="1.0"?><rss version="2.0"><channel><title>Feed</title></channel></rss>""",
                    System.Text.Encoding.UTF8,
                    "application/xml"),
            };
        };

        try
        {
            var unique = Guid.NewGuid().ToString("N")[..8];
            int sourceId;
            await using (var scope = fixture.Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
                var source = new ToolSource
                {
                    Name = $"Backoff Source {unique}",
                    SourceType = ToolSourceType.Rss,
                    BaseUrl = $"https://backoff-{unique}.example.test/rss.xml",
                    IsActive = true,
                    IsScheduled = true,
                    ScheduleIntervalMinutes = 10,
                    NextRunAt = DateTimeOffset.UtcNow.AddMinutes(-1),
                };
                db.ToolSources.Add(source);
                await db.SaveChangesAsync();
                sourceId = source.Id;
            }

            var pipeline = fixture.Factory.Services.GetRequiredService<AcquisitionPipelineService>();

            async Task<DateTimeOffset> RunScheduledFailureAsync(int attemptNumber)
            {
                var jobId = Guid.NewGuid();
                var claimId = Guid.NewGuid();
                var createdAt = DateTimeOffset.UtcNow;
                await using (var scope = fixture.Factory.Services.CreateAsyncScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
                    await db.ToolSources
                        .Where(s => s.Id == sourceId)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.NextRunAt, createdAt.AddMinutes(10)));
                    db.AcquisitionJobs.Add(new AcquisitionJob
                    {
                        Id = jobId,
                        SourceId = sourceId,
                        JobType = AcquisitionJobType.RssFeed,
                        TriggerType = AcquisitionTriggerType.Scheduled,
                        Status = AcquisitionJobStatus.Processing,
                        AttemptCount = 3,
                        NextAttemptAt = createdAt,
                        ProcessingStartedAt = createdAt,
                        ClaimId = claimId,
                        CreatedAt = createdAt,
                    });
                    await db.SaveChangesAsync();
                }

                await pipeline.ProcessJobAsync(
                    new ClaimedAcquisitionJob(jobId, sourceId, AcquisitionJobType.RssFeed, AcquisitionTriggerType.Scheduled, null, 3, claimId, createdAt),
                    CancellationToken.None);

                await using var verifyScope = fixture.Factory.Services.CreateAsyncScope();
                var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AICompassDbContext>();
                var updated = await verifyDb.ToolSources.AsNoTracking().SingleAsync(s => s.Id == sourceId);
                Assert.Equal(attemptNumber, updated.ConsecutiveFailures);
                Assert.NotNull(updated.NextRunAt);
                return updated.NextRunAt!.Value;
            }

            // 1st failure: ~10m backoff
            var afterFirst = await RunScheduledFailureAsync(1);
            Assert.InRange(afterFirst, DateTimeOffset.UtcNow.AddMinutes(9), DateTimeOffset.UtcNow.AddMinutes(11));

            // 2nd failure: ~20m backoff
            var afterSecond = await RunScheduledFailureAsync(2);
            Assert.InRange(afterSecond, DateTimeOffset.UtcNow.AddMinutes(19), DateTimeOffset.UtcNow.AddMinutes(21));

            // 3rd failure: ~40m backoff
            var afterThird = await RunScheduledFailureAsync(3);
            Assert.InRange(afterThird, DateTimeOffset.UtcNow.AddMinutes(39), DateTimeOffset.UtcNow.AddMinutes(41));

            // Manual failure must NOT alter scheduled NextRunAt
            var manualJobId = Guid.NewGuid();
            var manualClaimId = Guid.NewGuid();
            var manualCreatedAt = DateTimeOffset.UtcNow;
            await using (var scope = fixture.Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
                db.AcquisitionJobs.Add(new AcquisitionJob
                {
                    Id = manualJobId,
                    SourceId = sourceId,
                    JobType = AcquisitionJobType.RssFeed,
                    TriggerType = AcquisitionTriggerType.Manual,
                    Status = AcquisitionJobStatus.Processing,
                    AttemptCount = 3,
                    NextAttemptAt = manualCreatedAt,
                    ProcessingStartedAt = manualCreatedAt,
                    ClaimId = manualClaimId,
                    CreatedAt = manualCreatedAt,
                });
                await db.SaveChangesAsync();
            }

            await pipeline.ProcessJobAsync(
                new ClaimedAcquisitionJob(manualJobId, sourceId, AcquisitionJobType.RssFeed, AcquisitionTriggerType.Manual, null, 3, manualClaimId, manualCreatedAt),
                CancellationToken.None);

            await using (var scope = fixture.Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
                var afterManual = await db.ToolSources.AsNoTracking().SingleAsync(s => s.Id == sourceId);
                Assert.Equal(4, afterManual.ConsecutiveFailures);
                Assert.Equal(afterThird, afterManual.NextRunAt);

                // Simulate high failure count -> 24h cap
                await db.ToolSources
                    .Where(s => s.Id == sourceId)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.ConsecutiveFailures, 15));
            }

            var afterCapped = await RunScheduledFailureAsync(16);
            Assert.InRange(afterCapped, DateTimeOffset.UtcNow.AddHours(23.9), DateTimeOffset.UtcNow.AddHours(24.1));

            // Admin scheduling change while a job is running must NOT be overwritten
            var raceJobId = Guid.NewGuid();
            var raceClaimId = Guid.NewGuid();
            var raceCreatedAt = DateTimeOffset.UtcNow;
            var adminNextRunAt = raceCreatedAt.AddMinutes(45);
            await using (var scope = fixture.Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
                await db.ToolSources
                    .Where(s => s.Id == sourceId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(x => x.ScheduleIntervalMinutes, 45)
                        .SetProperty(x => x.NextRunAt, adminNextRunAt));
                db.AcquisitionJobs.Add(new AcquisitionJob
                {
                    Id = raceJobId,
                    SourceId = sourceId,
                    JobType = AcquisitionJobType.RssFeed,
                    TriggerType = AcquisitionTriggerType.Scheduled,
                    Status = AcquisitionJobStatus.Processing,
                    AttemptCount = 3,
                    NextAttemptAt = raceCreatedAt,
                    ProcessingStartedAt = raceCreatedAt,
                    ClaimId = raceClaimId,
                    CreatedAt = raceCreatedAt,
                });
                await db.SaveChangesAsync();
            }

            await pipeline.ProcessJobAsync(
                new ClaimedAcquisitionJob(raceJobId, sourceId, AcquisitionJobType.RssFeed, AcquisitionTriggerType.Scheduled, null, 3, raceClaimId, raceCreatedAt.AddMinutes(-5)),
                CancellationToken.None);

            await using (var scope = fixture.Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
                var preserved = await db.ToolSources.AsNoTracking().SingleAsync(s => s.Id == sourceId);
                Assert.Equal(adminNextRunAt, preserved.NextRunAt);
            }

            // Successful recovery resets ConsecutiveFailures to 0
            returnSuccess = true;
            var okJobId = Guid.NewGuid();
            var okClaimId = Guid.NewGuid();
            var okCreatedAt = DateTimeOffset.UtcNow;
            await using (var scope = fixture.Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
                db.AcquisitionJobs.Add(new AcquisitionJob
                {
                    Id = okJobId,
                    SourceId = sourceId,
                    JobType = AcquisitionJobType.RssFeed,
                    TriggerType = AcquisitionTriggerType.Scheduled,
                    Status = AcquisitionJobStatus.Processing,
                    AttemptCount = 1,
                    NextAttemptAt = okCreatedAt,
                    ProcessingStartedAt = okCreatedAt,
                    ClaimId = okClaimId,
                    CreatedAt = okCreatedAt,
                });
                await db.SaveChangesAsync();
            }

            await pipeline.ProcessJobAsync(
                new ClaimedAcquisitionJob(okJobId, sourceId, AcquisitionJobType.RssFeed, AcquisitionTriggerType.Scheduled, null, 1, okClaimId, okCreatedAt),
                CancellationToken.None);

            await using (var scope = fixture.Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
                var recovered = await db.ToolSources.AsNoTracking().SingleAsync(s => s.Id == sourceId);
                Assert.Equal(0, recovered.ConsecutiveFailures);
                Assert.Null(recovered.LastErrorSummary);
                Assert.NotNull(recovered.LastSuccessAt);
            }
        }
        finally
        {
            dnsSwitch.OverrideResolver = null;
            transportSwitch.OverrideHandler = null;
        }
    }

    [Fact]
    public async Task GetJob_ReturnsAccurateTotalItemCountAndTruncationFlag()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        using var client = helpers.CreateStatelessHttpsClient();
        var admin = await helpers.CreateUserAsync(ApplicationRoles.Admin);
        var token = fixture.Factory!.CreateAccessTokenForTests(
            admin, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.Admin]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        async Task<Guid> SeedJobWithItemsAsync(int itemCount)
        {
            var jobId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            await using var scope = fixture.Factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            db.AcquisitionJobs.Add(new AcquisitionJob
            {
                Id = jobId,
                JobType = AcquisitionJobType.BulkUrls,
                TriggerType = AcquisitionTriggerType.Manual,
                Status = AcquisitionJobStatus.Completed,
                DiscoveredCount = itemCount,
                ProcessedCount = itemCount,
                NextAttemptAt = now,
                CreatedAt = now,
                CompletedAt = now,
            });
            for (var i = 0; i < itemCount; i++)
            {
                db.AcquisitionJobItems.Add(new AcquisitionJobItem
                {
                    AcquisitionJobId = jobId,
                    RawUrl = $"https://item-{i}.example.test",
                    Outcome = AcquisitionItemOutcome.Created,
                    CreatedAt = now,
                    ProcessedAt = now,
                });
            }
            await db.SaveChangesAsync();
            return jobId;
        }

        var jobUnder = await SeedJobWithItemsAsync(3);
        var jobExact = await SeedJobWithItemsAsync(500);
        var jobOver = await SeedJobWithItemsAsync(505);

        using (var resp = await client.GetAsync($"/api/admin/acquisition/jobs/{jobUnder}"))
        {
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            Assert.Equal(3, doc.RootElement.GetProperty("items").GetArrayLength());
            Assert.Equal(3, doc.RootElement.GetProperty("totalItemCount").GetInt32());
            Assert.False(doc.RootElement.GetProperty("itemsTruncated").GetBoolean());
        }

        using (var resp = await client.GetAsync($"/api/admin/acquisition/jobs/{jobExact}"))
        {
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            Assert.Equal(500, doc.RootElement.GetProperty("items").GetArrayLength());
            Assert.Equal(500, doc.RootElement.GetProperty("totalItemCount").GetInt32());
            Assert.False(doc.RootElement.GetProperty("itemsTruncated").GetBoolean());
        }

        using (var resp = await client.GetAsync($"/api/admin/acquisition/jobs/{jobOver}"))
        {
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            Assert.Equal(500, doc.RootElement.GetProperty("items").GetArrayLength());
            Assert.Equal(505, doc.RootElement.GetProperty("totalItemCount").GetInt32());
            Assert.True(doc.RootElement.GetProperty("itemsTruncated").GetBoolean());
        }
    }

    [Fact]
    public async Task CreateSource_ReturnsAccurateLocation_AndRunSource_EnforcesLockingAndActiveState()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        using var client = helpers.CreateStatelessHttpsClient();
        var admin = await helpers.CreateUserAsync(ApplicationRoles.Admin);
        var token = fixture.Factory!.CreateAccessTokenForTests(
            admin, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.Admin]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var unique = Guid.NewGuid().ToString("N")[..8];
        var baseUrl = $"https://obs-{unique}.example.test/rss.xml";

        using var createResp = await client.PostAsJsonAsync("/api/admin/acquisition/sources", new
        {
            Name = $"Obs Source {unique}",
            SourceType = "Rss",
            BaseUrl = baseUrl,
            IsActive = true,
            IsScheduled = false,
        });
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        using var createDoc = JsonDocument.Parse(await createResp.Content.ReadAsStringAsync());
        var sourceId = createDoc.RootElement.GetProperty("id").GetInt32();
        Assert.Equal($"/api/admin/acquisition/sources/{sourceId}", createResp.Headers.Location?.ToString());

        // Normal RunSource succeeds (202), second concurrent/duplicate returns 409
        using var run1 = await client.PostAsync($"/api/admin/acquisition/sources/{sourceId}/run", null);
        Assert.Equal(HttpStatusCode.Accepted, run1.StatusCode);
        using var run2 = await client.PostAsync($"/api/admin/acquisition/sources/{sourceId}/run", null);
        Assert.Equal(HttpStatusCode.Conflict, run2.StatusCode);

        // Cancel active job and deactivate source -> RunSource returns 409
        using var jobDoc = JsonDocument.Parse(await run1.Content.ReadAsStringAsync());
        var jobId = jobDoc.RootElement.GetProperty("id").GetGuid();
        using var cancelResp = await client.PostAsync($"/api/admin/acquisition/jobs/{jobId}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, cancelResp.StatusCode);

        using var deactivateResp = await client.PutAsJsonAsync($"/api/admin/acquisition/sources/{sourceId}", new
        {
            Name = $"Obs Source {unique}",
            SourceType = "Rss",
            BaseUrl = baseUrl,
            IsActive = false,
            IsScheduled = false,
        });
        Assert.Equal(HttpStatusCode.OK, deactivateResp.StatusCode);

        using var inactiveRunResp = await client.PostAsync($"/api/admin/acquisition/sources/{sourceId}/run", null);
        Assert.Equal(HttpStatusCode.Conflict, inactiveRunResp.StatusCode);
    }
}
