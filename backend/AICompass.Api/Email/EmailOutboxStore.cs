using System.Data;
using AICompass.Api.Data;
using AICompass.Api.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AICompass.Api.Email;

public sealed class EmailOutboxStore(AICompassDbContext dbContext)
{
    public static readonly TimeSpan CompletedMessageRetention = TimeSpan.FromDays(30);

    public async Task<IReadOnlyList<ClaimedEmailOutboxMessage>> ClaimBatchAsync(
        int batchSize,
        int maximumAttempts,
        DateTimeOffset now,
        TimeSpan processingLease,
        CancellationToken cancellationToken)
    {
        if (dbContext.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException(
                "ClaimBatchAsync cannot start a ReadCommitted transaction while another transaction is already active.");
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var connection = (SqlConnection)dbContext.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = (SqlTransaction)transaction.GetDbTransaction();
        command.CommandText = """
            UPDATE [dbo].[EmailOutboxMessages]
            SET [Status] = 3,
                [LastErrorSummary] = N'Maximum delivery attempts exhausted after abandoned processing.',
                [CompletedAt] = @Now,
                [ProcessingStartedAt] = NULL,
                [ClaimId] = NULL
            WHERE [Status] = 1
              AND [AttemptCount] >= @MaximumAttempts
              AND [ProcessingStartedAt] <= @AbandonedBefore;

            ;WITH [claimable] AS
            (
                SELECT TOP (@BatchSize) [Id]
                FROM [dbo].[EmailOutboxMessages] WITH (UPDLOCK, READPAST, READCOMMITTEDLOCK)
                WHERE [AttemptCount] < @MaximumAttempts
                  AND (([Status] = 0 AND [NextAttemptAt] <= @Now)
                       OR ([Status] = 1 AND [ProcessingStartedAt] <= @AbandonedBefore))
                ORDER BY [CreatedAt], [Id]
            )
            UPDATE [target]
            SET [target].[Status] = 1,
                [target].[AttemptCount] = [target].[AttemptCount] + 1,
                [target].[ProcessingStartedAt] = @Now,
                [target].[ClaimId] = NEWID()
            OUTPUT inserted.[Id], inserted.[Recipient], inserted.[MessageType],
                   inserted.[ProtectedPayload], inserted.[AttemptCount], inserted.[ClaimId]
            FROM [dbo].[EmailOutboxMessages] AS [target]
            INNER JOIN [claimable] ON [target].[Id] = [claimable].[Id];
            """;
        AddParameter(command, "@BatchSize", SqlDbType.Int, batchSize);
        AddParameter(command, "@MaximumAttempts", SqlDbType.Int, maximumAttempts);
        AddParameter(command, "@Now", SqlDbType.DateTimeOffset, now);
        AddParameter(command, "@AbandonedBefore", SqlDbType.DateTimeOffset, now - processingLease);

        var messages = new List<ClaimedEmailOutboxMessage>(batchSize);
        await using (var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                messages.Add(new ClaimedEmailOutboxMessage(
                    reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                    reader.GetInt32(4), reader.GetGuid(5)));
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return messages;
    }

    public Task<int> MarkSentAsync(Guid id, Guid claimId, DateTimeOffset now, CancellationToken cancellationToken) =>
        dbContext.EmailOutboxMessages
            .Where(message => message.Id == id && message.ClaimId == claimId && message.Status == EmailOutboxStatus.Processing)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(message => message.Status, EmailOutboxStatus.Sent)
                .SetProperty(message => message.SentAt, now)
                .SetProperty(message => message.CompletedAt, now)
                .SetProperty(message => message.ProcessingStartedAt, (DateTimeOffset?)null)
                .SetProperty(message => message.ClaimId, (Guid?)null)
                .SetProperty(message => message.LastErrorSummary, (string?)null), cancellationToken);

    public Task<int> MarkFailedOrRetryAsync(
        ClaimedEmailOutboxMessage message,
        int maximumAttempts,
        DateTimeOffset now,
        TimeSpan retryDelay,
        string safeErrorSummary,
        CancellationToken cancellationToken) =>
        dbContext.EmailOutboxMessages
            .Where(row => row.Id == message.Id && row.ClaimId == message.ClaimId && row.Status == EmailOutboxStatus.Processing)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(row => row.Status, message.AttemptCount >= maximumAttempts ? EmailOutboxStatus.Failed : EmailOutboxStatus.Pending)
                .SetProperty(row => row.NextAttemptAt, now + retryDelay)
                .SetProperty(row => row.CompletedAt, message.AttemptCount >= maximumAttempts ? now : (DateTimeOffset?)null)
                .SetProperty(row => row.LastErrorSummary, safeErrorSummary)
                .SetProperty(row => row.ProcessingStartedAt, (DateTimeOffset?)null)
                .SetProperty(row => row.ClaimId, (Guid?)null), cancellationToken);

    public Task<int> MarkPermanentFailedAsync(
        Guid id,
        Guid claimId,
        DateTimeOffset now,
        string safeErrorSummary,
        CancellationToken cancellationToken) =>
        dbContext.EmailOutboxMessages
            .Where(row => row.Id == id && row.ClaimId == claimId && row.Status == EmailOutboxStatus.Processing)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(row => row.Status, EmailOutboxStatus.Failed)
                .SetProperty(row => row.CompletedAt, now)
                .SetProperty(row => row.LastErrorSummary, safeErrorSummary)
                .SetProperty(row => row.ProcessingStartedAt, (DateTimeOffset?)null)
                .SetProperty(row => row.ClaimId, (Guid?)null), cancellationToken);

    public Task<int> PurgeCompletedAsync(DateTimeOffset now, int batchSize, CancellationToken cancellationToken)
    {
        var completedBefore = now - CompletedMessageRetention;
        var eligibleIds = dbContext.EmailOutboxMessages
            .AsNoTracking()
            .Where(message =>
                (message.Status == EmailOutboxStatus.Sent || message.Status == EmailOutboxStatus.Failed) &&
                message.CompletedAt != null && message.CompletedAt <= completedBefore)
            .OrderBy(message => message.CompletedAt)
            .ThenBy(message => message.Id)
            .Select(message => message.Id)
            .Take(batchSize);

        return dbContext.EmailOutboxMessages
            .Where(message => eligibleIds.Contains(message.Id))
            .ExecuteDeleteAsync(cancellationToken);
    }

    private static void AddParameter(SqlCommand command, string name, SqlDbType type, object value) =>
        command.Parameters.Add(new SqlParameter(name, type) { Value = value });
}

public sealed record ClaimedEmailOutboxMessage(
    Guid Id,
    string Recipient,
    string MessageType,
    string ProtectedPayload,
    int AttemptCount,
    Guid ClaimId);
