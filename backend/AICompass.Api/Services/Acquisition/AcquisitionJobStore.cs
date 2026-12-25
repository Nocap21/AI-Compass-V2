using System.Data;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AICompass.Api.Services.Acquisition;

public sealed record ClaimedAcquisitionJob(
    Guid Id,
    int? SourceId,
    AcquisitionJobType JobType,
    AcquisitionTriggerType TriggerType,
    string? PayloadJson,
    int AttemptCount,
    Guid ClaimId,
    DateTimeOffset? CreatedAt = null);

public sealed record AcquisitionJobCounters(
    int DiscoveredCount,
    int ProcessedCount,
    int CreatedCount,
    int DuplicateCount,
    int InvalidCount,
    int FailedCount);

public sealed class AcquisitionJobStore(AICompassDbContext dbContext)
{
    public async Task<int> MaterializeDueScheduledJobsAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (dbContext.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("Cannot materialize scheduled jobs while another transaction is active.");
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var connection = (SqlConnection)dbContext.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = (SqlTransaction)transaction.GetDbTransaction();
        command.CommandText = """
            DECLARE @InsertedSources TABLE ([SourceId] int NOT NULL);

            ;WITH [due_sources] AS
            (
                SELECT [s].[Id], [s].[SourceType], [s].[ScheduleIntervalMinutes]
                FROM [dbo].[ToolSources] AS [s] WITH (UPDLOCK, READPAST, READCOMMITTEDLOCK)
                WHERE [s].[IsActive] = 1
                  AND [s].[IsScheduled] = 1
                  AND [s].[ScheduleIntervalMinutes] IS NOT NULL
                  AND [s].[ScheduleIntervalMinutes] > 0
                  AND ([s].[NextRunAt] IS NULL OR [s].[NextRunAt] <= @Now)
                  AND NOT EXISTS (
                      SELECT 1
                      FROM [dbo].[AcquisitionJobs] AS [j]
                      WHERE [j].[SourceId] = [s].[Id]
                        AND [j].[Status] IN (0, 1)
                  )
            )
            INSERT INTO [dbo].[AcquisitionJobs]
            (
                [Id], [SourceId], [JobType], [TriggerType], [Status], [AttemptCount],
                [NextAttemptAt], [DiscoveredCount], [ProcessedCount], [CreatedCount],
                [DuplicateCount], [InvalidCount], [FailedCount], [CreatedAt], [CancellationRequested]
            )
            OUTPUT inserted.[SourceId] INTO @InsertedSources ([SourceId])
            SELECT
                NEWID(),
                [d].[Id],
                CASE [d].[SourceType]
                    WHEN N'Rss' THEN N'RssFeed'
                    WHEN N'Sitemap' THEN N'Sitemap'
                    WHEN N'GitHubDataset' THEN N'GitHubDataset'
                    ELSE N'Sitemap'
                END,
                N'Scheduled',
                0,
                0,
                @Now,
                0, 0, 0, 0, 0, 0,
                @Now,
                0
            FROM [due_sources] AS [d];

            UPDATE [s]
            SET [s].[NextRunAt] = DATEADD(MINUTE, [s].[ScheduleIntervalMinutes], @Now)
            FROM [dbo].[ToolSources] AS [s]
            INNER JOIN @InsertedSources AS [i] ON [s].[Id] = [i].[SourceId];

            SELECT COUNT(*) FROM @InsertedSources;
            """;
        command.Parameters.Add(new SqlParameter("@Now", SqlDbType.DateTimeOffset) { Value = now });

        var scalar = await command.ExecuteScalarAsync(cancellationToken);
        var inserted = scalar is int count ? count : Convert.ToInt32(scalar);
        await transaction.CommitAsync(cancellationToken);
        return inserted;
    }

    public async Task<IReadOnlyList<ClaimedAcquisitionJob>> ClaimJobsAsync(
        int maxJobs,
        int maximumAttempts,
        DateTimeOffset now,
        TimeSpan processingLease,
        CancellationToken cancellationToken)
    {
        if (dbContext.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("ClaimJobsAsync cannot start a transaction while another transaction is active.");
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var connection = (SqlConnection)dbContext.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = (SqlTransaction)transaction.GetDbTransaction();
        command.CommandText = """
            UPDATE [dbo].[AcquisitionJobs]
            SET [Status] = 5,
                [CompletedAt] = @Now,
                [LastErrorSummary] = N'Cancelled before processing started.'
            WHERE [Status] = 0
              AND [CancellationRequested] = 1;

            UPDATE [dbo].[AcquisitionJobs]
            SET [Status] = 4,
                [LastErrorSummary] = N'Maximum execution attempts exhausted after abandoned processing.',
                [CompletedAt] = @Now,
                [ProcessingStartedAt] = NULL,
                [ClaimId] = NULL
            WHERE [Status] = 1
              AND [AttemptCount] >= @MaximumAttempts
              AND [ProcessingStartedAt] <= @AbandonedBefore;

            ;WITH [claimable] AS
            (
                SELECT TOP (@MaxJobs) [Id]
                FROM [dbo].[AcquisitionJobs] WITH (UPDLOCK, READPAST, READCOMMITTEDLOCK)
                WHERE [AttemptCount] < @MaximumAttempts
                  AND [CancellationRequested] = 0
                  AND (([Status] = 0 AND [NextAttemptAt] <= @Now)
                       OR ([Status] = 1 AND [ProcessingStartedAt] <= @AbandonedBefore))
                ORDER BY [CreatedAt], [Id]
            )
            UPDATE [target]
            SET [target].[Status] = 1,
                [target].[AttemptCount] = [target].[AttemptCount] + 1,
                [target].[ProcessingStartedAt] = @Now,
                [target].[StartedAt] = COALESCE([target].[StartedAt], @Now),
                [target].[ClaimId] = NEWID()
            OUTPUT inserted.[Id], inserted.[SourceId], inserted.[JobType], inserted.[TriggerType],
                   inserted.[PayloadJson], inserted.[AttemptCount], inserted.[ClaimId], inserted.[CreatedAt]
            FROM [dbo].[AcquisitionJobs] AS [target]
            INNER JOIN [claimable] ON [target].[Id] = [claimable].[Id];
            """;

        command.Parameters.Add(new SqlParameter("@MaxJobs", SqlDbType.Int) { Value = maxJobs });
        command.Parameters.Add(new SqlParameter("@MaximumAttempts", SqlDbType.Int) { Value = maximumAttempts });
        command.Parameters.Add(new SqlParameter("@Now", SqlDbType.DateTimeOffset) { Value = now });
        command.Parameters.Add(new SqlParameter("@AbandonedBefore", SqlDbType.DateTimeOffset) { Value = now - processingLease });

        var jobs = new List<ClaimedAcquisitionJob>(maxJobs);
        await using (var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var id = reader.GetGuid(0);
                int? sourceId = reader.IsDBNull(1) ? null : reader.GetInt32(1);
                var jobType = Enum.Parse<AcquisitionJobType>(reader.GetString(2));
                var triggerType = Enum.Parse<AcquisitionTriggerType>(reader.GetString(3));
                var payloadJson = reader.IsDBNull(4) ? null : reader.GetString(4);
                var attemptCount = reader.GetInt32(5);
                var claimId = reader.GetGuid(6);
                var createdAt = reader.GetDateTimeOffset(7);

                jobs.Add(new ClaimedAcquisitionJob(id, sourceId, jobType, triggerType, payloadJson, attemptCount, claimId, createdAt));
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return jobs;
    }

    public Task<int> MarkCompletedAsync(
        Guid jobId,
        Guid claimId,
        AcquisitionJobStatus finalStatus,
        AcquisitionJobCounters counters,
        DateTimeOffset now,
        string? lastErrorSummary,
        CancellationToken cancellationToken) =>
        dbContext.AcquisitionJobs
            .Where(job => job.Id == jobId && job.ClaimId == claimId && job.Status == AcquisitionJobStatus.Processing)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(job => job.Status, finalStatus)
                .SetProperty(job => job.DiscoveredCount, counters.DiscoveredCount)
                .SetProperty(job => job.ProcessedCount, counters.ProcessedCount)
                .SetProperty(job => job.CreatedCount, counters.CreatedCount)
                .SetProperty(job => job.DuplicateCount, counters.DuplicateCount)
                .SetProperty(job => job.InvalidCount, counters.InvalidCount)
                .SetProperty(job => job.FailedCount, counters.FailedCount)
                .SetProperty(job => job.CompletedAt, now)
                .SetProperty(job => job.ProcessingStartedAt, (DateTimeOffset?)null)
                .SetProperty(job => job.ClaimId, (Guid?)null)
                .SetProperty(job => job.LastErrorSummary, lastErrorSummary), cancellationToken);

    public Task<int> MarkRetryAsync(
        Guid jobId,
        Guid claimId,
        DateTimeOffset nextAttemptAt,
        string errorSummary,
        CancellationToken cancellationToken) =>
        dbContext.AcquisitionJobs
            .Where(job => job.Id == jobId && job.ClaimId == claimId && job.Status == AcquisitionJobStatus.Processing)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(job => job.Status, AcquisitionJobStatus.Pending)
                .SetProperty(job => job.NextAttemptAt, nextAttemptAt)
                .SetProperty(job => job.ProcessingStartedAt, (DateTimeOffset?)null)
                .SetProperty(job => job.ClaimId, (Guid?)null)
                .SetProperty(job => job.LastErrorSummary, errorSummary), cancellationToken);

    public Task<bool> IsCancellationRequestedAsync(Guid jobId, CancellationToken cancellationToken) =>
        dbContext.AcquisitionJobs
            .AsNoTracking()
            .Where(job => job.Id == jobId)
            .Select(job => job.CancellationRequested)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> RenewLeaseAsync(
        Guid jobId,
        Guid claimId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var rowsAffected = await dbContext.AcquisitionJobs
            .Where(job =>
                job.Id == jobId &&
                job.ClaimId == claimId &&
                job.Status == AcquisitionJobStatus.Processing &&
                !job.CancellationRequested)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(job => job.ProcessingStartedAt, now), cancellationToken);

        return rowsAffected > 0;
    }

    public Task<bool> IsClaimActiveAsync(
        Guid jobId,
        Guid claimId,
        CancellationToken cancellationToken) =>
        dbContext.AcquisitionJobs
            .AsNoTracking()
            .AnyAsync(job =>
                job.Id == jobId &&
                job.ClaimId == claimId &&
                job.Status == AcquisitionJobStatus.Processing, cancellationToken);

    public async Task<bool> SaveItemsIfClaimActiveAsync(
        Guid jobId,
        Guid claimId,
        IReadOnlyCollection<AcquisitionJobItem> items,
        CancellationToken cancellationToken)
    {
        if (items.Count == 0)
        {
            return await IsClaimActiveAsync(jobId, claimId, cancellationToken);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var stillActive = await dbContext.AcquisitionJobs
            .FromSqlInterpolated($"SELECT * FROM [dbo].[AcquisitionJobs] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {jobId} AND [ClaimId] = {claimId} AND [Status] = {(int)AcquisitionJobStatus.Processing}")
            .AsNoTracking()
            .AnyAsync(cancellationToken);

        if (!stillActive)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        dbContext.AcquisitionJobItems.AddRange(items);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
