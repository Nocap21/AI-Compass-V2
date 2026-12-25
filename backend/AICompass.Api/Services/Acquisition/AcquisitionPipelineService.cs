using System.Collections.Concurrent;
using System.Text;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using AICompass.Api.Services.Acquisition.Adapters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AICompass.Api.Services.Acquisition;

public sealed class AcquisitionPipelineService(
    IServiceScopeFactory scopeFactory,
    IEnumerable<IAcquisitionSourceAdapter> adapters,
    ISafeHttpFetcher httpFetcher,
    IUrlNormalizer urlNormalizer,
    IHtmlMetadataExtractor metadataExtractor,
    HostRateLimiter hostRateLimiter,
    IOptions<AcquisitionOptions> options,
    TimeProvider timeProvider,
    ILogger<AcquisitionPipelineService> logger)
{
    private static readonly string[] AllowedHtmlMediaTypes =
    [
        "text/html",
        "application/xhtml+xml",
    ];

    public async Task ProcessJobAsync(ClaimedAcquisitionJob claimedJob, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        await using var jobScope = scopeFactory.CreateAsyncScope();
        var dbContext = jobScope.ServiceProvider.GetRequiredService<AICompassDbContext>();
        var jobStore = jobScope.ServiceProvider.GetRequiredService<AcquisitionJobStore>();

        ToolSource? source = null;
        if (claimedJob.SourceId.HasValue)
        {
            source = await dbContext.ToolSources
                .AsNoTracking()
                .SingleOrDefaultAsync(s => s.Id == claimedJob.SourceId.Value, cancellationToken);
        }

        var adapter = adapters.FirstOrDefault(a => a.JobType == claimedJob.JobType);
        if (adapter is null)
        {
            await jobStore.MarkCompletedAsync(
                claimedJob.Id,
                claimedJob.ClaimId,
                AcquisitionJobStatus.Failed,
                new AcquisitionJobCounters(0, 0, 0, 0, 0, 0),
                timeProvider.GetUtcNow(),
                "No source adapter registered for job type.",
                cancellationToken);
            return;
        }

        var entityJob = new AcquisitionJob
        {
            Id = claimedJob.Id,
            SourceId = claimedJob.SourceId,
            JobType = claimedJob.JobType,
            TriggerType = claimedJob.TriggerType,
            PayloadJson = claimedJob.PayloadJson,
            AttemptCount = claimedJob.AttemptCount,
        };

        var discovery = await adapter.DiscoverAsync(entityJob, source, cancellationToken);
        if (!discovery.Succeeded)
        {
            var now = timeProvider.GetUtcNow();
            var errorSummary = Truncate(discovery.ErrorMessage ?? "Source discovery failed.", 500);

            if (discovery.IsTransientFailure && claimedJob.AttemptCount < settings.MaximumAttempts)
            {
                var delay = GetRetryDelay(settings, claimedJob.AttemptCount);
                await jobStore.MarkRetryAsync(claimedJob.Id, claimedJob.ClaimId, now + delay, errorSummary, cancellationToken);
                logger.LogWarning("Transient discovery failure for job {JobId} (attempt {Attempt}): {Code}",
                    claimedJob.Id, claimedJob.AttemptCount, discovery.ErrorCode);
                return;
            }

            await jobStore.MarkCompletedAsync(
                claimedJob.Id,
                claimedJob.ClaimId,
                AcquisitionJobStatus.Failed,
                new AcquisitionJobCounters(0, 0, 0, 0, 0, 1),
                now,
                errorSummary,
                cancellationToken);

            await UpdateSourceHealthAsync(dbContext, claimedJob.SourceId, now, succeeded: false, errorSummary, cancellationToken);
            return;
        }

        var dedupedSeeds = DeduplicateSeedsInBatch(claimedJob.Id, discovery.Candidates, out var batchDuplicates);
        var itemsBag = new ConcurrentBag<AcquisitionJobItem>(batchDuplicates);

        var processedCount = batchDuplicates.Count;
        var createdCount = 0;
        var duplicateCount = batchDuplicates.Count;
        var invalidCount = 0;
        var failedCount = 0;
        var cancelled = false;
        using var jobCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        try
        {
            await Parallel.ForEachAsync(
                dedupedSeeds,
                new ParallelOptions
                {
                    CancellationToken = jobCts.Token,
                    MaxDegreeOfParallelism = Math.Max(1, settings.MaxConcurrentUrlsPerJob),
                },
                async (seed, token) =>
                {
                    var (item, wasCancelled) = await ProcessCandidateAsync(claimedJob.Id, claimedJob.SourceId, seed, settings, token);
                    if (wasCancelled)
                    {
                        cancelled = true;
                        jobCts.Cancel();
                        return;
                    }

                    if (item is null)
                    {
                        return;
                    }

                    itemsBag.Add(item);
                    Interlocked.Increment(ref processedCount);

                    switch (item.Outcome)
                    {
                        case AcquisitionItemOutcome.Created:
                            Interlocked.Increment(ref createdCount);
                            break;
                        case AcquisitionItemOutcome.Duplicate:
                            Interlocked.Increment(ref duplicateCount);
                            break;
                        case AcquisitionItemOutcome.ValidationFailed:
                            Interlocked.Increment(ref invalidCount);
                            break;
                        case AcquisitionItemOutcome.FetchFailed:
                            Interlocked.Increment(ref failedCount);
                            break;
                    }
                });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (jobCts.IsCancellationRequested)
        {
            cancelled = true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Acquisition job {JobId} failed during candidate processing.", claimedJob.Id);
            var now = timeProvider.GetUtcNow();
            var errorSummary = Truncate("Acquisition job failed unexpectedly during processing.", 500);
            if (claimedJob.AttemptCount < settings.MaximumAttempts)
            {
                var delay = GetRetryDelay(settings, claimedJob.AttemptCount);
                await jobStore.MarkRetryAsync(claimedJob.Id, claimedJob.ClaimId, now + delay, errorSummary, cancellationToken);
                return;
            }

            await jobStore.MarkCompletedAsync(
                claimedJob.Id,
                claimedJob.ClaimId,
                AcquisitionJobStatus.Failed,
                new AcquisitionJobCounters(discovery.Candidates.Count, processedCount, createdCount, duplicateCount, invalidCount, failedCount + 1),
                now,
                errorSummary,
                cancellationToken);
            await UpdateSourceHealthAsync(dbContext, claimedJob.SourceId, now, succeeded: false, errorSummary, cancellationToken);
            return;
        }

        if (!itemsBag.IsEmpty)
        {
            dbContext.AcquisitionJobItems.AddRange(itemsBag);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var completedAt = timeProvider.GetUtcNow();
        var counters = new AcquisitionJobCounters(
            discovery.Candidates.Count,
            processedCount,
            createdCount,
            duplicateCount,
            invalidCount,
            failedCount);

        var finalStatus = cancelled
            ? AcquisitionJobStatus.Cancelled
            : (invalidCount > 0 || failedCount > 0)
                ? AcquisitionJobStatus.CompletedWithErrors
                : AcquisitionJobStatus.Completed;

        await jobStore.MarkCompletedAsync(
            claimedJob.Id,
            claimedJob.ClaimId,
            finalStatus,
            counters,
            completedAt,
            cancelled ? "Job cancelled by administrator." : null,
            cancellationToken);

        if (!cancelled)
        {
            await UpdateSourceHealthAsync(dbContext, claimedJob.SourceId, completedAt, succeeded: true, null, cancellationToken);
        }
    }

    private List<AcquisitionCandidateSeed> DeduplicateSeedsInBatch(
        Guid jobId,
        IReadOnlyList<AcquisitionCandidateSeed> seeds,
        out List<AcquisitionJobItem> batchDuplicates)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unique = new List<AcquisitionCandidateSeed>(seeds.Count);
        batchDuplicates = [];
        var now = timeProvider.GetUtcNow();

        foreach (var seed in seeds)
        {
            if (urlNormalizer.TryNormalizePublicHttpUrl(seed.RawUrl, out var normalized, out _))
            {
                if (!seen.Add(normalized))
                {
                    batchDuplicates.Add(new AcquisitionJobItem
                    {
                        AcquisitionJobId = jobId,
                        RawUrl = Truncate(seed.RawUrl, 2048),
                        NormalizedUrl = normalized,
                        ExternalReferenceId = seed.ExternalReferenceId is null ? null : Truncate(seed.ExternalReferenceId, 256),
                        Outcome = AcquisitionItemOutcome.Duplicate,
                        ErrorCode = "DUPLICATE_IN_BATCH",
                        Message = "Duplicate URL within the same acquisition batch.",
                        CreatedAt = now,
                        ProcessedAt = now,
                    });
                    continue;
                }
            }

            unique.Add(seed);
        }

        return unique;
    }

    private async Task<(AcquisitionJobItem? Item, bool WasCancelled)> ProcessCandidateAsync(
        Guid jobId,
        int? sourceId,
        AcquisitionCandidateSeed seed,
        AcquisitionOptions settings,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var rawUrl = Truncate(seed.RawUrl, 2048);

        await using var itemScope = scopeFactory.CreateAsyncScope();
        var itemJobStore = itemScope.ServiceProvider.GetRequiredService<AcquisitionJobStore>();
        if (await itemJobStore.IsCancellationRequestedAsync(jobId, cancellationToken))
        {
            return (null, true);
        }

        var dbContext = itemScope.ServiceProvider.GetRequiredService<AICompassDbContext>();
        var categoryMapper = itemScope.ServiceProvider.GetRequiredService<ICategoryMapper>();
        var candidateValidator = itemScope.ServiceProvider.GetRequiredService<ICandidateValidator>();
        var duplicateDetector = itemScope.ServiceProvider.GetRequiredService<IToolDuplicateDetector>();

        ExtractedPageMetadata? pageMeta = null;
        var officialUrl = seed.RawUrl;

        if (seed.RequiresHtmlFetch)
        {
            if (!urlNormalizer.TryNormalizePublicHttpUrl(seed.RawUrl, out var normalizedSeedUrl, out var urlError))
            {
                return (CreateItem(jobId, rawUrl, null, seed.ExternalReferenceId, AcquisitionItemOutcome.ValidationFailed,
                    null, null, urlError ?? "INVALID_URL", "URL is not a valid public HTTP/HTTPS address.", now), false);
            }

            var host = new Uri(normalizedSeedUrl).IdnHost;
            await hostRateLimiter.WaitAsync(host, settings.PerHostMinDelay, cancellationToken);

            var fetchResult = await httpFetcher.FetchAsync(
                normalizedSeedUrl,
                new SafeHttpFetchRequestOptions(
                    AllowedHtmlMediaTypes,
                    settings.MaxHtmlResponseBytes,
                    "text/html, application/xhtml+xml"),
                cancellationToken);

            if (!fetchResult.Succeeded)
            {
                var outcome = fetchResult.ErrorCode is "INVALID_URL" or "UNSUPPORTED_SCHEME" or "EMBEDDED_CREDENTIALS_NOT_ALLOWED"
                    ? AcquisitionItemOutcome.ValidationFailed
                    : AcquisitionItemOutcome.FetchFailed;

                return (CreateItem(jobId, rawUrl, normalizedSeedUrl, seed.ExternalReferenceId, outcome,
                    null, fetchResult.StatusCode, fetchResult.ErrorCode, fetchResult.ErrorMessage, now), false);
            }

            var html = Encoding.UTF8.GetString(fetchResult.Content);
            pageMeta = metadataExtractor.Extract(html, fetchResult.FinalUrl);
            officialUrl = pageMeta.CanonicalUrl ?? fetchResult.FinalUrl;
        }

        var categoryHint = !string.IsNullOrWhiteSpace(seed.CategoryHint) ? seed.CategoryHint : pageMeta?.CategoryHint;
        var tags = seed.Tags.Count > 0 ? seed.Tags : (pageMeta?.Tags ?? []);
        var categoryId = await categoryMapper.MatchCategoryIdAsync(categoryHint, tags, cancellationToken);

        var validation = candidateValidator.Validate(officialUrl, pageMeta, seed, categoryId, sourceId);
        if (!validation.IsValid || validation.Candidate is null)
        {
            return (CreateItem(jobId, rawUrl, null, seed.ExternalReferenceId, AcquisitionItemOutcome.ValidationFailed,
                null, null, validation.ErrorCode, validation.ErrorMessage, now), false);
        }

        var candidate = validation.Candidate;
        var duplicateCheck = await duplicateDetector.CheckDuplicateAsync(
            dbContext,
            candidate.NormalizedOfficialUrl,
            candidate.SourceId,
            candidate.ExternalReferenceId,
            cancellationToken);

        if (duplicateCheck.IsDuplicate)
        {
            return (CreateItem(jobId, rawUrl, candidate.NormalizedOfficialUrl, candidate.ExternalReferenceId,
                AcquisitionItemOutcome.Duplicate, duplicateCheck.ExistingToolId, null, "DUPLICATE_TOOL",
                duplicateCheck.Reason, now), false);
        }

        for (var slugAttempt = 0; slugAttempt < 2; slugAttempt++)
        {
            var slug = await SlugHelper.CreateUniqueToolSlugAsync(dbContext, candidate.Name, cancellationToken);
            var tool = new AiTool
            {
                Name = candidate.Name,
                Slug = slug,
                ShortDescription = candidate.ShortDescription,
                Description = candidate.Description,
                OfficialUrl = candidate.OfficialUrl,
                NormalizedOfficialUrl = candidate.NormalizedOfficialUrl,
                LogoUrl = candidate.LogoUrl,
                CategoryId = candidate.CategoryId,
                SourceId = candidate.SourceId,
                SourceUrl = candidate.SourceUrl,
                ExternalReferenceId = candidate.ExternalReferenceId,
                AcquisitionMethod = candidate.AcquisitionMethod,
                VerificationStatus = VerificationStatus.Pending,
                ApprovalStatus = ApprovalStatus.Pending,
                IsPublished = false,
                CreatedAt = now,
            };

            dbContext.AiTools.Add(tool);
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                return (CreateItem(jobId, rawUrl, candidate.NormalizedOfficialUrl, candidate.ExternalReferenceId,
                    AcquisitionItemOutcome.Created, tool.Id, null, null, "Candidate saved as pending review.", now), false);
            }
            catch (DbUpdateException ex) when (duplicateDetector.IsDuplicateConstraintViolation(ex))
            {
                dbContext.ChangeTracker.Clear();
                return (CreateItem(jobId, rawUrl, candidate.NormalizedOfficialUrl, candidate.ExternalReferenceId,
                    AcquisitionItemOutcome.Duplicate, null, null, "DUPLICATE_CONCURRENT",
                    "Duplicate tool detected by database constraint.", now), false);
            }
            catch (DbUpdateException ex) when (SlugHelper.IsUniqueConstraintCollision(ex, "UX_AiTools_Slug"))
            {
                dbContext.ChangeTracker.Clear();
            }
        }

        return (CreateItem(jobId, rawUrl, candidate.NormalizedOfficialUrl, candidate.ExternalReferenceId,
            AcquisitionItemOutcome.FetchFailed, null, null, "SLUG_COLLISION",
            "Could not allocate a unique slug after retries.", now), false);
    }

    private static AcquisitionJobItem CreateItem(
        Guid jobId,
        string rawUrl,
        string? normalizedUrl,
        string? externalRef,
        AcquisitionItemOutcome outcome,
        int? aiToolId,
        int? httpStatusCode,
        string? errorCode,
        string? message,
        DateTimeOffset now) =>
        new()
        {
            AcquisitionJobId = jobId,
            RawUrl = rawUrl,
            NormalizedUrl = normalizedUrl,
            ExternalReferenceId = externalRef is null ? null : Truncate(externalRef, 256),
            Outcome = outcome,
            AiToolId = aiToolId,
            HttpStatusCode = httpStatusCode,
            ErrorCode = errorCode is null ? null : Truncate(errorCode, 64),
            Message = message is null ? null : Truncate(message, 500),
            CreatedAt = now,
            ProcessedAt = now,
        };

    private static async Task UpdateSourceHealthAsync(
        AICompassDbContext dbContext,
        int? sourceId,
        DateTimeOffset now,
        bool succeeded,
        string? errorSummary,
        CancellationToken cancellationToken)
    {
        if (!sourceId.HasValue) return;

        if (succeeded)
        {
            await dbContext.ToolSources
                .Where(s => s.Id == sourceId.Value)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(s => s.LastCheckedAt, now)
                    .SetProperty(s => s.LastSuccessAt, now)
                    .SetProperty(s => s.ConsecutiveFailures, 0)
                    .SetProperty(s => s.LastErrorSummary, (string?)null), cancellationToken);
        }
        else
        {
            await dbContext.ToolSources
                .Where(s => s.Id == sourceId.Value)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(s => s.LastCheckedAt, now)
                    .SetProperty(s => s.ConsecutiveFailures, s => s.ConsecutiveFailures + 1)
                    .SetProperty(s => s.LastErrorSummary, errorSummary), cancellationToken);
        }
    }

    private static TimeSpan GetRetryDelay(AcquisitionOptions settings, int attemptCount)
    {
        var multiplier = Math.Pow(2, Math.Clamp(attemptCount - 1, 0, 30));
        var ticks = Math.Min(settings.MaximumRetryDelay.Ticks, settings.InitialRetryDelay.Ticks * multiplier);
        return TimeSpan.FromTicks(Math.Max(1, (long)ticks));
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
