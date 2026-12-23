using Microsoft.Extensions.Options;

namespace AICompass.Api.Services.Acquisition;

public sealed class AcquisitionWorker(
    IServiceScopeFactory scopeFactory,
    AcquisitionPipelineService pipelineService,
    IOptions<AcquisitionOptions> options,
    TimeProvider timeProvider,
    ILogger<AcquisitionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.PollInterval);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Acquisition worker polling failed; the worker will retry on its next poll.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        IReadOnlyList<ClaimedAcquisitionJob> claimedJobs;

        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<AcquisitionJobStore>();
            var now = timeProvider.GetUtcNow();
            await store.MaterializeDueScheduledJobsAsync(now, cancellationToken);
            claimedJobs = await store.ClaimJobsAsync(
                settings.MaxConcurrentJobs,
                settings.MaximumAttempts,
                now,
                settings.ProcessingLease,
                cancellationToken);
        }

        if (claimedJobs.Count == 0)
        {
            return 0;
        }

        await Parallel.ForEachAsync(
            claimedJobs,
            new ParallelOptions
            {
                CancellationToken = cancellationToken,
                MaxDegreeOfParallelism = Math.Max(1, settings.MaxConcurrentJobs),
            },
            async (job, token) => await pipelineService.ProcessJobAsync(job, token));

        return claimedJobs.Count;
    }
}
