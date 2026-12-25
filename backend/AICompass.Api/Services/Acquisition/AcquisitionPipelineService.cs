using System.Collections.Concurrent;
using System.Data;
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

        using var jobCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var leaseCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var renewalTask = RenewLeaseLoopAsync(claimedJob.Id, claimedJob.ClaimId, settings.ProcessingLease, leaseCts.Token, jobCts);

        var discoveredCount = 0;
        var processedCount = 0;
        var createdCount = 0;
        var duplicateCount = 0;
        var invalidCount = 0;
        var failedCount = 0;
        var cancelled = false;
        var claimLost = false;

        try
        {
            var discovery = await adapter.DiscoverAsync(entityJob, source, jobCts.Token);
            if (!discovery.Succeeded)
            {
                await StopLeaseRenewalAsync(leaseCts, renewalTask);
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

                var failedRows = await jobStore.MarkCompletedAsync(
                    claimedJob.Id,
                    claimedJob.ClaimId,
                    AcquisitionJobStatus.Failed,
                    new AcquisitionJobCounters(0, 0, 0, 0, 0, 1),
                    now,
                    errorSummary,
                    cancellationToken);

                if (failedRows > 0)
                {
                    await UpdateSourceHealthAsync(dbContext, claimedJob, now, succeeded: false, errorSummary, cancellationToken);
                }
                return;
            }

            discoveredCount = discovery.Candidates.Count;
            var dedupedSeeds = DeduplicateSeedsInBatch(claimedJob.Id, discovery.Candidates, out var batchDuplicates);
            var itemsBag = new ConcurrentBag<AcquisitionJobItem>(batchDuplicates);
            processedCount = batchDuplicates.Count;
            duplicateCount = batchDuplicates.Count;

            var activeCategories = await jobScope.ServiceProvider
                .GetRequiredService<ICategoryMapper>()
                .LoadActiveCategoriesAsync(jobCts.Token);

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
                        var (item, wasCancelled, createdAtomically, lostClaim) =
                            await ProcessCandidateAsync(
                                claimedJob.Id,
                                claimedJob.ClaimId,
                                claimedJob.SourceId,
                                seed,
                                settings,
                                activeCategories,
                                token);
                        if (lostClaim)
                        {
                            claimLost = true;
                            jobCts.Cancel();
                            return;
                        }

                        if (wasCancelled)
                        {
                            cancelled = true;
                            jobCts.Cancel();
                            return;
                        }

                        if (createdAtomically)
                        {
                            Interlocked.Increment(ref processedCount);
                            Interlocked.Increment(ref createdCount);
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
                if (!claimLost)
                {
                    cancelled = await jobStore.IsCancellationRequestedAsync(claimedJob.Id, cancellationToken);
                    if (!cancelled)
                    {
                        claimLost = !await jobStore.IsClaimActiveAsync(claimedJob.Id, claimedJob.ClaimId, cancellationToken);
                    }
                }
            }

            await StopLeaseRenewalAsync(leaseCts, renewalTask);

            if (claimLost)
            {
                logger.LogWarning("Acquisition job {JobId} lost lease ownership (claim {ClaimId}); aborting stale writes.",
                    claimedJob.Id, claimedJob.ClaimId);
                return;
            }

            if (!await jobStore.SaveItemsIfClaimActiveAsync(claimedJob.Id, claimedJob.ClaimId, itemsBag.ToArray(), cancellationToken))
            {
                logger.LogWarning("Acquisition job {JobId} lost lease ownership before saving items (claim {ClaimId}).",
                    claimedJob.Id, claimedJob.ClaimId);
                return;
            }

            var completedAt = timeProvider.GetUtcNow();
            var counters = new AcquisitionJobCounters(
                discoveredCount,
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

            var completedRows = await jobStore.MarkCompletedAsync(
                claimedJob.Id,
                claimedJob.ClaimId,
                finalStatus,
                counters,
                completedAt,
                cancelled ? "Job cancelled by administrator." : null,
                cancellationToken);

            if (completedRows > 0 && !cancelled)
            {
                await UpdateSourceHealthAsync(dbContext, claimedJob, completedAt, succeeded: true, null, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (jobCts.IsCancellationRequested)
        {
            await StopLeaseRenewalAsync(leaseCts, renewalTask);
            if (claimLost)
            {
                return;
            }

            try
            {
                var isCancelled = await jobStore.IsCancellationRequestedAsync(claimedJob.Id, cancellationToken);
                if (!isCancelled)
                {
                    return;
                }

                await jobStore.MarkCompletedAsync(
                    claimedJob.Id,
                    claimedJob.ClaimId,
                    AcquisitionJobStatus.Cancelled,
                    new AcquisitionJobCounters(discoveredCount, processedCount, createdCount, duplicateCount, invalidCount, failedCount),
                    timeProvider.GetUtcNow(),
                    "Job cancelled by administrator.",
                    cancellationToken);
            }
            catch (Exception dbEx) when (dbEx is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger.LogError(dbEx, "Failed to record cancellation for acquisition job {JobId} (claim {ClaimId}).",
                    claimedJob.Id, claimedJob.ClaimId);
            }
        }
        catch (Exception ex)
        {
            await HandleUnexpectedJobFailureAsync(
                dbContext,
                jobStore,
                claimedJob,
                settings,
                new AcquisitionJobCounters(discoveredCount, processedCount, createdCount, duplicateCount, invalidCount, failedCount + 1),
                claimLost,
                leaseCts,
                renewalTask,
                ex,
                cancellationToken);
        }
        finally
        {
            await StopLeaseRenewalAsync(leaseCts, renewalTask);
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

    private async Task<(AcquisitionJobItem? Item, bool WasCancelled, bool CreatedAtomically, bool ClaimLost)> ProcessCandidateAsync(
        Guid jobId,
        Guid claimId,
        int? sourceId,
        AcquisitionCandidateSeed seed,
        AcquisitionOptions settings,
        IReadOnlyList<ActiveCategoryInfo> activeCategories,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var rawUrl = Truncate(seed.RawUrl, 2048);

        await using var itemScope = scopeFactory.CreateAsyncScope();
        var itemJobStore = itemScope.ServiceProvider.GetRequiredService<AcquisitionJobStore>();
        if (await itemJobStore.IsCancellationRequestedAsync(jobId, cancellationToken))
        {
            return (null, true, false, false);
        }

        if (!await itemJobStore.IsClaimActiveAsync(jobId, claimId, cancellationToken))
        {
            return (null, false, false, true);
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
                    null, null, urlError ?? "INVALID_URL", "URL is not a valid public HTTP/HTTPS address.", now), false, false, false);
            }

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
                    null, fetchResult.StatusCode, fetchResult.ErrorCode, fetchResult.ErrorMessage, now), false, false, false);
            }

            var html = Encoding.UTF8.GetString(fetchResult.Content);
            pageMeta = metadataExtractor.Extract(html, fetchResult.FinalUrl);
            officialUrl = pageMeta.CanonicalUrl ?? fetchResult.FinalUrl;
        }

        var categoryHint = !string.IsNullOrWhiteSpace(seed.CategoryHint) ? seed.CategoryHint : pageMeta?.CategoryHint;
        var tags = seed.Tags.Count > 0 ? seed.Tags : (pageMeta?.Tags ?? []);
        var categoryId = categoryMapper.MatchCategoryId(categoryHint, tags, activeCategories);

        var validation = candidateValidator.Validate(officialUrl, pageMeta, seed, categoryId, sourceId);
        if (!validation.IsValid || validation.Candidate is null)
        {
            return (CreateItem(jobId, rawUrl, null, seed.ExternalReferenceId, AcquisitionItemOutcome.ValidationFailed,
                null, null, validation.ErrorCode, validation.ErrorMessage, now), false, false, false);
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
                duplicateCheck.Reason, now), false, false, false);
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

            await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            try
            {
                var stillActive = await dbContext.AcquisitionJobs
                    .FromSqlInterpolated($"SELECT * FROM [dbo].[AcquisitionJobs] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {jobId} AND [ClaimId] = {claimId} AND [Status] = {(int)AcquisitionJobStatus.Processing}")
                    .AsNoTracking()
                    .AnyAsync(cancellationToken);

                if (!stillActive)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return (null, false, false, true);
                }

                dbContext.AiTools.Add(tool);
                await dbContext.SaveChangesAsync(cancellationToken);

                var createdItem = CreateItem(
                    jobId,
                    rawUrl,
                    candidate.NormalizedOfficialUrl,
                    candidate.ExternalReferenceId,
                    AcquisitionItemOutcome.Created,
                    tool.Id,
                    null,
                    null,
                    "Candidate saved as pending review.",
                    now);

                dbContext.AcquisitionJobItems.Add(createdItem);
                await dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return (null, false, true, false);
            }
            catch (DbUpdateException ex) when (duplicateDetector.IsDuplicateConstraintViolation(ex))
            {
                await RollbackSafelyAsync(transaction);
                dbContext.ChangeTracker.Clear();
                return (CreateItem(jobId, rawUrl, candidate.NormalizedOfficialUrl, candidate.ExternalReferenceId,
                    AcquisitionItemOutcome.Duplicate, null, null, "DUPLICATE_CONCURRENT",
                    "Duplicate tool detected by database constraint.", now), false, false, false);
            }
            catch (DbUpdateException ex) when (SlugHelper.IsUniqueConstraintCollision(ex, "UX_AiTools_Slug"))
            {
                await RollbackSafelyAsync(transaction);
                dbContext.ChangeTracker.Clear();
            }
            catch
            {
                await RollbackSafelyAsync(transaction);
                throw;
            }
        }

        return (CreateItem(jobId, rawUrl, candidate.NormalizedOfficialUrl, candidate.ExternalReferenceId,
            AcquisitionItemOutcome.FetchFailed, null, null, "SLUG_COLLISION",
            "Could not allocate a unique slug after retries.", now), false, false, false);
    }

    private async Task RenewLeaseLoopAsync(
        Guid jobId,
        Guid claimId,
        TimeSpan processingLease,
        CancellationToken leaseToken,
        CancellationTokenSource jobCts)
    {
        var intervalTicks = Math.Max(TimeSpan.FromMilliseconds(50).Ticks, processingLease.Ticks / 3);
        using var timer = new PeriodicTimer(TimeSpan.FromTicks(intervalTicks));

        try
        {
            while (await timer.WaitForNextTickAsync(leaseToken))
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var store = scope.ServiceProvider.GetRequiredService<AcquisitionJobStore>();
                var renewed = await store.RenewLeaseAsync(jobId, claimId, timeProvider.GetUtcNow(), leaseToken);
                if (!renewed)
                {
                    jobCts.Cancel();
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (leaseToken.IsCancellationRequested)
        {
            // Normal termination when job finishes or host shuts down.
        }
    }

    private static async Task StopLeaseRenewalAsync(CancellationTokenSource leaseCts, Task renewalTask)
    {
        if (!leaseCts.IsCancellationRequested)
        {
            leaseCts.Cancel();
        }

        try
        {
            await renewalTask;
        }
        catch (OperationCanceledException)
        {
            // Expected when stopping the renewal loop.
        }
    }

    private async Task HandleUnexpectedJobFailureAsync(
        AICompassDbContext dbContext,
        AcquisitionJobStore jobStore,
        ClaimedAcquisitionJob claimedJob,
        AcquisitionOptions settings,
        AcquisitionJobCounters counters,
        bool claimLost,
        CancellationTokenSource leaseCts,
        Task renewalTask,
        Exception ex,
        CancellationToken cancellationToken)
    {
        await StopLeaseRenewalAsync(leaseCts, renewalTask);
        logger.LogError(ex, "Acquisition job {JobId} failed unexpectedly during processing.", claimedJob.Id);

        if (claimLost || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        var errorSummary = Truncate("Acquisition job failed unexpectedly during processing.", 500);

        try
        {
            if (claimedJob.AttemptCount < settings.MaximumAttempts)
            {
                var delay = GetRetryDelay(settings, claimedJob.AttemptCount);
                await jobStore.MarkRetryAsync(claimedJob.Id, claimedJob.ClaimId, now + delay, errorSummary, cancellationToken);
                return;
            }

            var failedRows = await jobStore.MarkCompletedAsync(
                claimedJob.Id,
                claimedJob.ClaimId,
                AcquisitionJobStatus.Failed,
                counters,
                now,
                errorSummary,
                cancellationToken);
            if (failedRows > 0)
            {
                await UpdateSourceHealthAsync(dbContext, claimedJob, now, succeeded: false, errorSummary, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception dbEx)
        {
            logger.LogError(dbEx,
                "Failed to record failure state for acquisition job {JobId} (claim {ClaimId}); lease recovery remains available.",
                claimedJob.Id, claimedJob.ClaimId);
        }
    }

    private static async Task RollbackSafelyAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch
        {
            // Ignore secondary rollback errors.
        }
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
        ClaimedAcquisitionJob claimedJob,
        DateTimeOffset now,
        bool succeeded,
        string? errorSummary,
        CancellationToken cancellationToken)
    {
        if (!claimedJob.SourceId.HasValue) return;
        var sourceId = claimedJob.SourceId.Value;

        if (succeeded)
        {
            await dbContext.ToolSources
                .Where(s => s.Id == sourceId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(s => s.LastCheckedAt, now)
                    .SetProperty(s => s.LastSuccessAt, now)
                    .SetProperty(s => s.ConsecutiveFailures, 0)
                    .SetProperty(s => s.LastErrorSummary, (string?)null), cancellationToken);
            return;
        }

        await dbContext.ToolSources
            .Where(s => s.Id == sourceId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(s => s.LastCheckedAt, now)
                .SetProperty(s => s.ConsecutiveFailures, s => s.ConsecutiveFailures + 1)
                .SetProperty(s => s.LastErrorSummary, errorSummary), cancellationToken);

        if (claimedJob.TriggerType != AcquisitionTriggerType.Scheduled || !claimedJob.CreatedAt.HasValue)
        {
            return;
        }

        var snapshot = await dbContext.ToolSources
            .AsNoTracking()
            .Where(s => s.Id == sourceId)
            .Select(s => new
            {
                s.IsActive,
                s.IsScheduled,
                s.ScheduleIntervalMinutes,
                s.NextRunAt,
                s.ConsecutiveFailures,
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (snapshot is not { IsActive: true, IsScheduled: true, ScheduleIntervalMinutes: > 0, NextRunAt: not null })
        {
            return;
        }

        var expectedInitialNextRunAt = claimedJob.CreatedAt.Value.AddMinutes(snapshot.ScheduleIntervalMinutes.Value);
        if (snapshot.NextRunAt.Value != expectedInitialNextRunAt)
        {
            // An administrator updated scheduling after this job was materialized; do not overwrite NextRunAt.
            return;
        }

        var backoffDelay = GetScheduledFailureBackoff(snapshot.ScheduleIntervalMinutes.Value, snapshot.ConsecutiveFailures);
        var backedOffNextRunAt = now + backoffDelay;

        await dbContext.ToolSources
            .Where(s => s.Id == sourceId
                && s.IsActive
                && s.IsScheduled
                && s.ScheduleIntervalMinutes == snapshot.ScheduleIntervalMinutes
                && s.NextRunAt == snapshot.NextRunAt)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(s => s.NextRunAt, backedOffNextRunAt), cancellationToken);
    }

    private static TimeSpan GetScheduledFailureBackoff(int scheduleIntervalMinutes, int consecutiveFailures)
    {
        var baseDelay = TimeSpan.FromMinutes(scheduleIntervalMinutes);
        var maxCap = TimeSpan.FromTicks(Math.Max(TimeSpan.FromHours(24).Ticks, baseDelay.Ticks));
        var multiplier = Math.Pow(2, Math.Clamp(consecutiveFailures - 1, 0, 30));
        var scaledTicks = baseDelay.Ticks * multiplier;
        var boundedTicks = scaledTicks >= maxCap.Ticks ? maxCap.Ticks : (long)scaledTicks;
        return TimeSpan.FromTicks(Math.Max(baseDelay.Ticks, boundedTicks));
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
