using System.Net;
using System.Text;
using System.Text.Json;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using AICompass.Api.Services.Acquisition;
using AICompass.Api.Services.Acquisition.Adapters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class Part3CResilienceIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task ProcessJob_MalformedCandidateUrl_DoesNotAbortValidCandidatesInSameBatch()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var suffix = Guid.NewGuid().ToString("N");
        var malformedUrl = "http://:invalid-url";
        var percentQueryUrl = $"https://pct-{suffix}.example.test/tool?%ZZ=1";
        var validUrl = $"https://good-{suffix}.example.test/tool";

        var dnsSwitch = fixture.Factory!.Services.GetRequiredService<IntegrationTestDnsSwitch>();
        var transportSwitch = fixture.Factory.Services.GetRequiredService<IntegrationTestAcquisitionTransportSwitch>();
        dnsSwitch.OverrideResolver = _ => [IPAddress.Parse("93.184.216.34")];
        transportSwitch.OverrideHandler = request =>
        {
            var html = $$"""
                <!doctype html><html><head>
                <title>Good Tool {{request.RequestUri?.Host}}</title>
                <meta name="description" content="Valid description for batch resilience test.">
                </head><body></body></html>
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(html, Encoding.UTF8, "text/html"),
            };
        };

        var jobId = Guid.NewGuid();
        var claimId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var payloadJson = JsonSerializer.Serialize(new BulkUrlsJobPayload([malformedUrl, percentQueryUrl, validUrl]));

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

        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var pipeline = scope.ServiceProvider.GetRequiredService<AcquisitionPipelineService>();
            await pipeline.ProcessJobAsync(
                new ClaimedAcquisitionJob(jobId, null, AcquisitionJobType.BulkUrls, AcquisitionTriggerType.Manual, payloadJson, 1, claimId),
                CancellationToken.None);
        }

        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            var job = await db.AcquisitionJobs.AsNoTracking().SingleAsync(j => j.Id == jobId);
            Assert.Equal(AcquisitionJobStatus.CompletedWithErrors, job.Status);
            Assert.Equal(2, job.CreatedCount);
            Assert.Equal(1, job.InvalidCount);

            var validTool = await db.AiTools.AsNoTracking().SingleOrDefaultAsync(t => t.NormalizedOfficialUrl == validUrl);
            Assert.NotNull(validTool);
        }
    }

    [Fact]
    public async Task ProcessJob_WhenDiscoverAsyncThrows_TransitionsToRetryThenFailed_AndRespectsClaimId()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var adapterControl = new ThrowingAdapterControl();
        using var testFactory = new IntegrationTestApplicationFactory(
            fixture.Database,
            configureTestServices: services =>
            {
                services.AddSingleton(adapterControl);
                services.RemoveAll<IAcquisitionSourceAdapter>();
                services.AddSingleton<IAcquisitionSourceAdapter, ThrowingBulkUrlAdapter>();
            });
        testFactory.StartHostWithIsolatedConfiguration();

        var now = DateTimeOffset.UtcNow;
        var source = new ToolSource
        {
            Name = $"DiscoverFail-{Guid.NewGuid():N}",
            SourceType = ToolSourceType.Rss,
            BaseUrl = "https://example.test/fail.xml",
            IsActive = true,
            CreatedAt = now,
        };
        var retryJobId = Guid.NewGuid();
        var retryClaimId = Guid.NewGuid();
        var finalFailJobId = Guid.NewGuid();
        var finalFailClaimId = Guid.NewGuid();

        await using (var scope = testFactory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            db.ToolSources.Add(source);
            await db.SaveChangesAsync();

            db.AcquisitionJobs.AddRange(
                new AcquisitionJob
                {
                    Id = retryJobId,
                    SourceId = source.Id,
                    JobType = AcquisitionJobType.BulkUrls,
                    TriggerType = AcquisitionTriggerType.Manual,
                    Status = AcquisitionJobStatus.Processing,
                    AttemptCount = 1,
                    NextAttemptAt = now,
                    ProcessingStartedAt = now,
                    ClaimId = retryClaimId,
                    CreatedAt = now,
                },
                new AcquisitionJob
                {
                    Id = finalFailJobId,
                    SourceId = source.Id,
                    JobType = AcquisitionJobType.BulkUrls,
                    TriggerType = AcquisitionTriggerType.Manual,
                    Status = AcquisitionJobStatus.Processing,
                    AttemptCount = 3,
                    NextAttemptAt = now,
                    ProcessingStartedAt = now,
                    ClaimId = finalFailClaimId,
                    CreatedAt = now,
                });
            await db.SaveChangesAsync();
        }

        await using (var scope = testFactory.Services.CreateAsyncScope())
        {
            var pipeline = scope.ServiceProvider.GetRequiredService<AcquisitionPipelineService>();

            // 1. AttemptCount < MaximumAttempts -> Pending retry
            await pipeline.ProcessJobAsync(
                new ClaimedAcquisitionJob(retryJobId, source.Id, AcquisitionJobType.BulkUrls, AcquisitionTriggerType.Manual, null, 1, retryClaimId),
                CancellationToken.None);

            // 2. AttemptCount >= MaximumAttempts -> Failed + source health updated
            await pipeline.ProcessJobAsync(
                new ClaimedAcquisitionJob(finalFailJobId, source.Id, AcquisitionJobType.BulkUrls, AcquisitionTriggerType.Manual, null, 3, finalFailClaimId),
                CancellationToken.None);

            // 3. Stale ClaimId -> must NOT overwrite finalFailJobId
            await pipeline.ProcessJobAsync(
                new ClaimedAcquisitionJob(finalFailJobId, source.Id, AcquisitionJobType.BulkUrls, AcquisitionTriggerType.Manual, null, 3, Guid.NewGuid()),
                CancellationToken.None);
        }

        await using (var scope = testFactory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            var retried = await db.AcquisitionJobs.AsNoTracking().SingleAsync(j => j.Id == retryJobId);
            Assert.Equal(AcquisitionJobStatus.Pending, retried.Status);
            Assert.Null(retried.ClaimId);
            Assert.True(retried.NextAttemptAt > now);

            var failed = await db.AcquisitionJobs.AsNoTracking().SingleAsync(j => j.Id == finalFailJobId);
            Assert.Equal(AcquisitionJobStatus.Failed, failed.Status);
            Assert.Null(failed.ClaimId);

            var reloadedSource = await db.ToolSources.AsNoTracking().SingleAsync(s => s.Id == source.Id);
            Assert.Equal(1, reloadedSource.ConsecutiveFailures);
        }

        // 4. Host shutdown cancellation must propagate OperationCanceledException.
        using var shutdownCts = new CancellationTokenSource();
        shutdownCts.Cancel();
        await using (var scope = testFactory.Services.CreateAsyncScope())
        {
            var pipeline = scope.ServiceProvider.GetRequiredService<AcquisitionPipelineService>();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                pipeline.ProcessJobAsync(
                    new ClaimedAcquisitionJob(retryJobId, source.Id, AcquisitionJobType.BulkUrls, AcquisitionTriggerType.Manual, null, 1, retryClaimId),
                    shutdownCts.Token));
        }
    }

    [Fact]
    public async Task CategoryMapper_ReusesSingleLoadAcrossBatch_ExcludesInactive_AndPreservesAsyncCompatibility()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var suffix = Guid.NewGuid().ToString("N");
        var activeCat = new Category { Name = $"Writing {suffix}", Slug = $"writing-{suffix}", IsActive = true };
        var inactiveCat = new Category { Name = $"Inactive {suffix}", Slug = $"inactive-{suffix}", IsActive = false };

        await using (var scope = fixture.Factory!.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            db.Categories.AddRange(activeCat, inactiveCat);
            await db.SaveChangesAsync();
        }

        // Backward-compatible MatchCategoryIdAsync still works and excludes inactive categories.
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var mapper = scope.ServiceProvider.GetRequiredService<ICategoryMapper>();
            Assert.Equal(activeCat.Id, await mapper.MatchCategoryIdAsync($"Writing {suffix}", null, CancellationToken.None));
            Assert.Null(await mapper.MatchCategoryIdAsync($"Inactive {suffix}", null, CancellationToken.None));
        }

        // Multi-candidate job loads active categories exactly once via LoadActiveCategoriesAsync.
        var counter = new CategoryLoadCounter();
        using var countingFactory = new IntegrationTestApplicationFactory(
            fixture.Database,
            configureTestServices: services =>
            {
                services.AddSingleton(counter);
                services.RemoveAll<ICategoryMapper>();
                services.AddScoped<ICategoryMapper>(provider =>
                    new CountingCategoryMapper(
                        new CategoryMapper(provider.GetRequiredService<AICompassDbContext>()),
                        provider.GetRequiredService<CategoryLoadCounter>()));
            });
        countingFactory.StartHostWithIsolatedConfiguration();

        var dnsSwitch = countingFactory.Services.GetRequiredService<IntegrationTestDnsSwitch>();
        var transportSwitch = countingFactory.Services.GetRequiredService<IntegrationTestAcquisitionTransportSwitch>();
        dnsSwitch.OverrideResolver = _ => [IPAddress.Parse("93.184.216.34")];
        transportSwitch.OverrideHandler = request =>
        {
            var html = $$"""
                <!doctype html><html><head>
                <title>Cat Tool {{request.RequestUri?.Host}}</title>
                <meta name="description" content="Valid description for category batch test.">
                <meta name="keywords" content="Writing {{suffix}}, Inactive {{suffix}}">
                </head><body></body></html>
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(html, Encoding.UTF8, "text/html"),
            };
        };

        var urls = new[]
        {
            $"https://cat1-{suffix}.example.test/a",
            $"https://cat2-{suffix}.example.test/b",
            $"https://cat3-{suffix}.example.test/c",
        };
        var jobId = Guid.NewGuid();
        var claimId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var payloadJson = JsonSerializer.Serialize(new BulkUrlsJobPayload(urls));

        await using (var scope = countingFactory.Services.CreateAsyncScope())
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

        await using (var scope = countingFactory.Services.CreateAsyncScope())
        {
            var pipeline = scope.ServiceProvider.GetRequiredService<AcquisitionPipelineService>();
            await pipeline.ProcessJobAsync(
                new ClaimedAcquisitionJob(jobId, null, AcquisitionJobType.BulkUrls, AcquisitionTriggerType.Manual, payloadJson, 1, claimId),
                CancellationToken.None);
        }

        Assert.Equal(1, counter.LoadCount);
        Assert.Equal(3, counter.MatchCount);

        await using (var scope = countingFactory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            var createdTools = await db.AiTools.AsNoTracking()
                .Where(t => urls.Contains(t.NormalizedOfficialUrl!))
                .ToListAsync();
            Assert.Equal(3, createdTools.Count);
            Assert.All(createdTools, t => Assert.Equal(activeCat.Id, t.CategoryId));
        }
    }

    private sealed class ThrowingAdapterControl;

    private sealed class ThrowingBulkUrlAdapter : IAcquisitionSourceAdapter
    {
        public AcquisitionJobType JobType => AcquisitionJobType.BulkUrls;

        public Task<SourceDiscoveryResult> DiscoverAsync(
            AcquisitionJob job,
            ToolSource? source,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Simulated unexpected discovery crash.");
        }
    }

    private sealed class CategoryLoadCounter
    {
        public int LoadCount;
        public int MatchCount;
    }

    private sealed class CountingCategoryMapper(
        CategoryMapper inner,
        CategoryLoadCounter counter) : ICategoryMapper
    {
        public Task<IReadOnlyList<ActiveCategoryInfo>> LoadActiveCategoriesAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref counter.LoadCount);
            return inner.LoadActiveCategoriesAsync(cancellationToken);
        }

        public int? MatchCategoryId(
            string? categoryHint,
            IReadOnlyList<string>? tags,
            IReadOnlyList<ActiveCategoryInfo> activeCategories)
        {
            Interlocked.Increment(ref counter.MatchCount);
            return inner.MatchCategoryId(categoryHint, tags, activeCategories);
        }

        public Task<int?> MatchCategoryIdAsync(
            string? categoryHint,
            IReadOnlyList<string>? tags,
            CancellationToken cancellationToken) =>
            inner.MatchCategoryIdAsync(categoryHint, tags, cancellationToken);
    }
}
