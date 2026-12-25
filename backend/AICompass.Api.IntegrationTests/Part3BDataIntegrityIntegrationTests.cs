using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AICompass.Api.Authorization;
using AICompass.Api.Contracts;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using AICompass.Api.Services.Acquisition;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class Part3BDataIntegrityIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task MaterializeDueScheduledJobs_RespectsActiveJobs_AdvancesNextRunAtOnlyWhenInserted_AndIsConcurrencySafe()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var now = DateTimeOffset.UtcNow;
        var pendingSource = new ToolSource
        {
            Name = $"SchedPending-{Guid.NewGuid():N}",
            SourceType = ToolSourceType.Rss,
            BaseUrl = "https://example.test/pending.xml",
            IsActive = true,
            IsScheduled = true,
            ScheduleIntervalMinutes = 60,
            NextRunAt = now.AddMinutes(-5),
            CreatedAt = now,
        };
        var processingSource = new ToolSource
        {
            Name = $"SchedProc-{Guid.NewGuid():N}",
            SourceType = ToolSourceType.Rss,
            BaseUrl = "https://example.test/proc.xml",
            IsActive = true,
            IsScheduled = true,
            ScheduleIntervalMinutes = 60,
            NextRunAt = now.AddMinutes(-5),
            CreatedAt = now,
        };
        var readySource = new ToolSource
        {
            Name = $"SchedReady-{Guid.NewGuid():N}",
            SourceType = ToolSourceType.Rss,
            BaseUrl = "https://example.test/ready.xml",
            IsActive = true,
            IsScheduled = true,
            ScheduleIntervalMinutes = 60,
            NextRunAt = now.AddMinutes(-5),
            CreatedAt = now,
        };

        await using (var scope = fixture.Factory!.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            db.ToolSources.AddRange(pendingSource, processingSource, readySource);
            await db.SaveChangesAsync();

            db.AcquisitionJobs.AddRange(
                new AcquisitionJob
                {
                    Id = Guid.NewGuid(),
                    SourceId = pendingSource.Id,
                    JobType = AcquisitionJobType.RssFeed,
                    TriggerType = AcquisitionTriggerType.Manual,
                    Status = AcquisitionJobStatus.Pending,
                    NextAttemptAt = now,
                    CreatedAt = now,
                },
                new AcquisitionJob
                {
                    Id = Guid.NewGuid(),
                    SourceId = processingSource.Id,
                    JobType = AcquisitionJobType.RssFeed,
                    TriggerType = AcquisitionTriggerType.Manual,
                    Status = AcquisitionJobStatus.Processing,
                    NextAttemptAt = now,
                    ProcessingStartedAt = now,
                    ClaimId = Guid.NewGuid(),
                    CreatedAt = now,
                });
            await db.SaveChangesAsync();
        }

        // Concurrent scheduler calls must materialize only 1 scheduled job (for readySource) total.
        var results = await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
        {
            await using var scope = fixture.Factory.Services.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<AcquisitionJobStore>();
            return await store.MaterializeDueScheduledJobsAsync(now, CancellationToken.None);
        }));

        Assert.Equal(1, results.Sum());

        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            var reloadedPending = await db.ToolSources.AsNoTracking().SingleAsync(s => s.Id == pendingSource.Id);
            var reloadedProcessing = await db.ToolSources.AsNoTracking().SingleAsync(s => s.Id == processingSource.Id);
            var reloadedReady = await db.ToolSources.AsNoTracking().SingleAsync(s => s.Id == readySource.Id);

            // NextRunAt must NOT advance when an active Pending or Processing job blocked materialization.
            Assert.True(reloadedPending.NextRunAt <= now);
            Assert.True(reloadedProcessing.NextRunAt <= now);
            // NextRunAt MUST advance when the scheduled job was inserted.
            Assert.True(reloadedReady.NextRunAt > now);

            var readyJobs = await db.AcquisitionJobs.AsNoTracking()
                .Where(j => j.SourceId == readySource.Id && j.TriggerType == AcquisitionTriggerType.Scheduled)
                .ToListAsync();
            Assert.Single(readyJobs);
        }
    }

    [Fact]
    public async Task CancelJob_HandlesPendingProcessingTerminal_AndRacesSafelyWithClaimJobs()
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

        var now = DateTimeOffset.UtcNow;
        var pendingJob = new AcquisitionJob
        {
            Id = Guid.NewGuid(),
            JobType = AcquisitionJobType.BulkUrls,
            TriggerType = AcquisitionTriggerType.Manual,
            Status = AcquisitionJobStatus.Pending,
            NextAttemptAt = now,
            CreatedAt = now,
        };
        var processingJob = new AcquisitionJob
        {
            Id = Guid.NewGuid(),
            JobType = AcquisitionJobType.BulkUrls,
            TriggerType = AcquisitionTriggerType.Manual,
            Status = AcquisitionJobStatus.Processing,
            NextAttemptAt = now,
            ProcessingStartedAt = now,
            ClaimId = Guid.NewGuid(),
            CreatedAt = now,
        };
        var completedJob = new AcquisitionJob
        {
            Id = Guid.NewGuid(),
            JobType = AcquisitionJobType.BulkUrls,
            TriggerType = AcquisitionTriggerType.Manual,
            Status = AcquisitionJobStatus.Completed,
            NextAttemptAt = now,
            CompletedAt = now,
            CreatedAt = now,
        };

        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            db.AcquisitionJobs.AddRange(pendingJob, processingJob, completedJob);
            await db.SaveChangesAsync();
        }

        // 1. Pending -> Cancelled
        using var cancelPending = await client.PostAsync($"/api/admin/acquisition/jobs/{pendingJob.Id}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, cancelPending.StatusCode);
        var pendingDto = await cancelPending.Content.ReadFromJsonAsync<AdminAcquisitionJobDto>();
        Assert.Equal("Cancelled", pendingDto?.Status);
        Assert.True(pendingDto?.CancellationRequested);

        // 2. Processing -> remains Processing with CancellationRequested = true and ClaimId preserved
        using var cancelProcessing = await client.PostAsync($"/api/admin/acquisition/jobs/{processingJob.Id}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, cancelProcessing.StatusCode);
        var procDto = await cancelProcessing.Content.ReadFromJsonAsync<AdminAcquisitionJobDto>();
        Assert.Equal("Processing", procDto?.Status);
        Assert.True(procDto?.CancellationRequested);

        // 3. Terminal -> 409 Conflict
        using var cancelCompleted = await client.PostAsync($"/api/admin/acquisition/jobs/{completedJob.Id}/cancel", null);
        Assert.Equal(HttpStatusCode.Conflict, cancelCompleted.StatusCode);

        // 4. Race CancelJob vs ClaimJobsAsync across multiple Pending jobs -> never 500 or constraint violation.
        for (var i = 0; i < 6; i++)
        {
            var raceJobId = Guid.NewGuid();
            await using (var scope = fixture.Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
                db.AcquisitionJobs.Add(new AcquisitionJob
                {
                    Id = raceJobId,
                    JobType = AcquisitionJobType.BulkUrls,
                    TriggerType = AcquisitionTriggerType.Manual,
                    Status = AcquisitionJobStatus.Pending,
                    NextAttemptAt = now.AddMinutes(-1),
                    CreatedAt = now.AddMinutes(-1),
                });
                await db.SaveChangesAsync();
            }

            var claimTask = Task.Run(async () =>
            {
                await using var scope = fixture.Factory.Services.CreateAsyncScope();
                var store = scope.ServiceProvider.GetRequiredService<AcquisitionJobStore>();
                return await store.ClaimJobsAsync(5, 3, DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5), CancellationToken.None);
            });
            var cancelTask = client.PostAsync($"/api/admin/acquisition/jobs/{raceJobId}/cancel", null);

            await Task.WhenAll(claimTask, cancelTask);
            using var raceResp = await cancelTask;
            Assert.Equal(HttpStatusCode.OK, raceResp.StatusCode);
        }
    }

    [Fact]
    public async Task AdminTools_CreateAndUpdate_SynchronizeNormalizedOfficialUrl_AndRejectDuplicatesWith409()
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

        var slugSuffix = Guid.NewGuid().ToString("N");
        var url1 = $"https://norm-{slugSuffix}.example.test/app?utm_source=test";
        var url1Equivalent = $"https://norm-{slugSuffix}.example.test/app?ref=other";
        var url2 = $"https://second-{slugSuffix}.example.test/app";
        var url2Updated = $"https://updated-{slugSuffix}.example.test/app?utm_medium=social";

        using var create1 = await client.PostAsJsonAsync("/api/admin/tools", new
        {
            Name = $"Norm1-{slugSuffix}",
            ShortDescription = "First normalized tool.",
            OfficialUrl = url1,
        });
        Assert.Equal(HttpStatusCode.Created, create1.StatusCode);
        var tool1 = await create1.Content.ReadFromJsonAsync<AdminAiToolDto>();
        Assert.NotNull(tool1);

        var detail1 = await client.GetFromJsonAsync<AdminAiToolDetailDto>($"/api/admin/tools/{tool1.Id}");
        Assert.Equal($"https://norm-{slugSuffix}.example.test/app", detail1?.NormalizedOfficialUrl);

        // Canonically equivalent URL must return 409 Conflict.
        using var createDup = await client.PostAsJsonAsync("/api/admin/tools", new
        {
            Name = $"NormDup-{slugSuffix}",
            ShortDescription = "Duplicate canonical URL.",
            OfficialUrl = url1Equivalent,
        });
        Assert.Equal(HttpStatusCode.Conflict, createDup.StatusCode);

        using var create2 = await client.PostAsJsonAsync("/api/admin/tools", new
        {
            Name = $"Norm2-{slugSuffix}",
            ShortDescription = "Second tool.",
            OfficialUrl = url2,
        });
        Assert.Equal(HttpStatusCode.Created, create2.StatusCode);
        var tool2 = await create2.Content.ReadFromJsonAsync<AdminAiToolDto>();
        Assert.NotNull(tool2);

        // Updating OfficialUrl updates NormalizedOfficialUrl.
        using var update2 = await client.PutAsJsonAsync($"/api/admin/tools/{tool2.Id}", new
        {
            Name = $"Norm2-{slugSuffix}",
            ShortDescription = "Second tool updated.",
            OfficialUrl = url2Updated,
        });
        Assert.Equal(HttpStatusCode.OK, update2.StatusCode);
        var detail2 = await client.GetFromJsonAsync<AdminAiToolDetailDto>($"/api/admin/tools/{tool2.Id}");
        Assert.Equal($"https://updated-{slugSuffix}.example.test/app", detail2?.NormalizedOfficialUrl);

        // Updating tool2 to tool1's canonical URL returns 409 and preserves tool2's original URLs.
        using var updateConflict = await client.PutAsJsonAsync($"/api/admin/tools/{tool2.Id}", new
        {
            Name = $"Norm2-{slugSuffix}",
            ShortDescription = "Conflict attempt.",
            OfficialUrl = url1Equivalent,
        });
        Assert.Equal(HttpStatusCode.Conflict, updateConflict.StatusCode);

        var detail2After = await client.GetFromJsonAsync<AdminAiToolDetailDto>($"/api/admin/tools/{tool2.Id}");
        Assert.Equal(url2Updated, detail2After?.OfficialUrl);
        Assert.Equal($"https://updated-{slugSuffix}.example.test/app", detail2After?.NormalizedOfficialUrl);
    }

    [Fact]
    public async Task ProcessJob_CommitsAiToolAndProvenanceAtomically_EvenIfLaterCandidateCancels()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var suffix = Guid.NewGuid().ToString("N");
        var firstUrl = $"https://atomic-first-{suffix}.example.test/tool";
        var secondUrl = $"https://atomic-second-{suffix}.example.test/tool";

        var dnsSwitch = fixture.Factory!.Services.GetRequiredService<IntegrationTestDnsSwitch>();
        var transportSwitch = fixture.Factory.Services.GetRequiredService<IntegrationTestAcquisitionTransportSwitch>();
        dnsSwitch.OverrideResolver = _ => [IPAddress.Parse("93.184.216.34")];
        var jobId = Guid.NewGuid();
        var claimId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var payloadJson = JsonSerializer.Serialize(new AICompass.Api.Services.Acquisition.Adapters.BulkUrlsJobPayload([firstUrl, secondUrl]));
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            db.AcquisitionJobs.Add(new AcquisitionJob
            {
                Id = jobId,
                JobType = AcquisitionJobType.BulkUrls,
                TriggerType = AcquisitionTriggerType.Manual,
                Status = AcquisitionJobStatus.Processing,
                AttemptCount = 1,
                NextAttemptAt = now,
                ProcessingStartedAt = now,
                ClaimId = claimId,
                PayloadJson = payloadJson,
                CreatedAt = now,
            });
            await db.SaveChangesAsync();
        }

        // Let atomic-first commit its AiTool + AcquisitionJobItem, then have atomic-second trigger cancellation.
        transportSwitch.OverrideHandler = request =>
        {
            if (request.RequestUri?.Host.StartsWith("atomic-second-", StringComparison.OrdinalIgnoreCase) == true)
            {
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < deadline)
                {
                    using var checkScope = fixture.Factory.Services.CreateScope();
                    var db = checkScope.ServiceProvider.GetRequiredService<AICompassDbContext>();
                    if (db.AiTools.AsNoTracking().Any(t => t.NormalizedOfficialUrl == firstUrl))
                    {
                        db.AcquisitionJobs.Where(j => j.Id == jobId)
                            .ExecuteUpdate(s => s.SetProperty(j => j.CancellationRequested, true));
                        break;
                    }
                    Thread.Sleep(25);
                }
            }

            var html = $$"""
                <!doctype html><html><head>
                <title>Atomic Tool {{request.RequestUri?.Host}}</title>
                <meta name="description" content="Valid description for atomic provenance verification.">
                </head><body></body></html>
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(html, Encoding.UTF8, "text/html"),
            };
        };

        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var pipeline = scope.ServiceProvider.GetRequiredService<AcquisitionPipelineService>();
            await pipeline.ProcessJobAsync(
                new ClaimedAcquisitionJob(
                    jobId,
                    null,
                    AcquisitionJobType.BulkUrls,
                    AcquisitionTriggerType.Manual,
                    payloadJson,
                    1,
                    claimId),
                CancellationToken.None);
        }

        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            var createdTool = await db.AiTools.AsNoTracking().SingleAsync(t => t.NormalizedOfficialUrl == firstUrl);
            var provenance = await db.AcquisitionJobItems.AsNoTracking()
                .SingleOrDefaultAsync(i => i.AcquisitionJobId == jobId && i.AiToolId == createdTool.Id);

            Assert.NotNull(provenance);
            Assert.Equal(AcquisitionItemOutcome.Created, provenance.Outcome);
        }
    }

    [Fact]
    public async Task LeaseRenewal_And_StaleClaimProtection_PreventReclaimAndStaleWrites()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var now = DateTimeOffset.UtcNow;
        var source = new ToolSource
        {
            Name = $"LeaseSrc-{Guid.NewGuid():N}",
            SourceType = ToolSourceType.Rss,
            BaseUrl = "https://example.test/lease.xml",
            IsActive = true,
            CreatedAt = now,
        };

        var jobId = Guid.NewGuid();
        var oldClaimId = Guid.NewGuid();
        await using (var scope = fixture.Factory!.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            db.ToolSources.Add(source);
            await db.SaveChangesAsync();

            db.AcquisitionJobs.Add(new AcquisitionJob
            {
                Id = jobId,
                SourceId = source.Id,
                JobType = AcquisitionJobType.BulkUrls,
                TriggerType = AcquisitionTriggerType.Manual,
                Status = AcquisitionJobStatus.Processing,
                AttemptCount = 1,
                NextAttemptAt = now,
                ProcessingStartedAt = now.AddMinutes(-10),
                ClaimId = oldClaimId,
                CreatedAt = now.AddMinutes(-10),
            });
            await db.SaveChangesAsync();
        }

        // 1. Active worker renews lease before reclamation; expired lease is reclaimed with new ClaimId.
        ClaimedAcquisitionJob reclaimed;
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<AcquisitionJobStore>();
            var claimed = await store.ClaimJobsAsync(5, 3, now, TimeSpan.FromMinutes(5), CancellationToken.None);
            reclaimed = Assert.Single(claimed, j => j.Id == jobId);
            Assert.NotEqual(oldClaimId, reclaimed.ClaimId);

            // Active new ClaimId can renew its lease.
            Assert.True(await store.RenewLeaseAsync(jobId, reclaimed.ClaimId, now.AddSeconds(10), CancellationToken.None));
            // Old ClaimId cannot renew, save items, complete, or retry.
            Assert.False(await store.RenewLeaseAsync(jobId, oldClaimId, now.AddSeconds(15), CancellationToken.None));

            var staleItem = new AcquisitionJobItem
            {
                AcquisitionJobId = jobId,
                RawUrl = "https://stale.example.test/tool",
                Outcome = AcquisitionItemOutcome.FetchFailed,
                ErrorCode = "STALE",
                CreatedAt = now,
                ProcessedAt = now,
            };
            Assert.False(await store.SaveItemsIfClaimActiveAsync(jobId, oldClaimId, [staleItem], CancellationToken.None));
            Assert.Equal(0, await store.MarkCompletedAsync(jobId, oldClaimId, AcquisitionJobStatus.Completed,
                new AcquisitionJobCounters(1, 1, 0, 0, 0, 0), now, null, CancellationToken.None));
            Assert.Equal(0, await store.MarkRetryAsync(jobId, oldClaimId, now.AddMinutes(1), "stale", CancellationToken.None));

            // Reclaimed job with renewed lease is NOT reclaimed again when ClaimJobsAsync runs at now + 4m.
            var notReclaimed = await store.ClaimJobsAsync(5, 3, now.AddMinutes(4), TimeSpan.FromMinutes(5), CancellationToken.None);
            Assert.DoesNotContain(notReclaimed, j => j.Id == jobId);

            // Cancelling job stops lease renewal.
            await dbContextSetCancel(scope, jobId);
            Assert.False(await store.RenewLeaseAsync(jobId, reclaimed.ClaimId, now.AddMinutes(4), CancellationToken.None));
        }

        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            var items = await db.AcquisitionJobItems.AsNoTracking().Where(i => i.AcquisitionJobId == jobId).ToListAsync();
            Assert.Empty(items);
        }

        static async Task dbContextSetCancel(IServiceScope scope, Guid id)
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            await db.AcquisitionJobs.Where(j => j.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(j => j.CancellationRequested, true));
        }
    }
}
