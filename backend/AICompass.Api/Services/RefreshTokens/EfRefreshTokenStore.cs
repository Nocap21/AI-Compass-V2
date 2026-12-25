using System.Data;
using AICompass.Api.Data;
using AICompass.Api.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AICompass.Api.Services.RefreshTokens;

public sealed class EfRefreshTokenStore(AICompassDbContext dbContext) : IRefreshTokenStore
{
    public async Task AddAsync(RefreshToken token, CancellationToken cancellationToken)
    {
        dbContext.RefreshTokens.Add(token);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task<RefreshToken?> FindByTokenHashAsync(byte[] tokenHash, CancellationToken cancellationToken) =>
        dbContext.RefreshTokens
            .AsNoTracking()
            .SingleOrDefaultAsync(token => token.TokenHash == tokenHash, cancellationToken);

    public Task<bool> IsFamilyConsistentAsync(
        string userId,
        Guid familyId,
        DateTimeOffset familyExpiresAt,
        CancellationToken cancellationToken) =>
        dbContext.RefreshTokens
            .AsNoTracking()
            .Where(token => token.FamilyId == familyId)
            .AllAsync(token => token.UserId == userId && token.FamilyExpiresAt == familyExpiresAt, cancellationToken);

    public async Task<RefreshTokenRotationWriteStatus> TryConsumeAndAddSuccessorAsync(
        Guid predecessorId,
        byte[] expectedRowVersion,
        RefreshToken successor,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            // The self-FK is immediate in SQL Server. Insert the successor as consumed
            // inside this transaction so the predecessor can reference it, then activate it.
            // The schema requires ConsumedAt > CreatedAt. This temporary value is
            // transaction-local and is cleared before commit.
            successor.ConsumedAt = now.AddTicks(1);
            dbContext.RefreshTokens.Add(successor);
            await dbContext.SaveChangesAsync(cancellationToken);

            var rowsAffected = await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [dbo].[RefreshTokens]
                SET [ConsumedAt] = {now}, [ReplacedByTokenId] = {successor.Id}
                WHERE [Id] = {predecessorId}
                  AND [RowVersion] = {expectedRowVersion}
                  AND [UserId] = {successor.UserId}
                  AND [FamilyId] = {successor.FamilyId}
                  AND [FamilyExpiresAt] = {successor.FamilyExpiresAt}
                  AND [ConsumedAt] IS NULL
                  AND [RevokedAt] IS NULL
                  AND [ExpiresAt] > {now}
                  AND [FamilyExpiresAt] > {now}
                  AND NOT EXISTS (
                      SELECT 1
                      FROM [dbo].[RefreshTokens] AS [family]
                      WHERE [family].[FamilyId] = {successor.FamilyId}
                        AND ([family].[UserId] <> {successor.UserId}
                             OR [family].[FamilyExpiresAt] <> {successor.FamilyExpiresAt}));
                """, cancellationToken);

            if (rowsAffected != 1)
            {
                DetachSuccessor(successor);
                await RollbackSafelyAsync(transaction);
                return RefreshTokenRotationWriteStatus.ConcurrencyConflict;
            }

            successor.ConsumedAt = null;
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return RefreshTokenRotationWriteStatus.Rotated;
        }
        catch (DbUpdateConcurrencyException)
        {
            DetachSuccessor(successor);
            await RollbackSafelyAsync(transaction);
            return RefreshTokenRotationWriteStatus.ConcurrencyConflict;
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception) || IsDeadlock(exception))
        {
            DetachSuccessor(successor);
            await RollbackSafelyAsync(transaction);
            return RefreshTokenRotationWriteStatus.ConcurrencyConflict;
        }
        catch (SqlException exception) when (exception.Number == 1205)
        {
            DetachSuccessor(successor);
            await RollbackSafelyAsync(transaction);
            return RefreshTokenRotationWriteStatus.ConcurrencyConflict;
        }
        catch
        {
            DetachSuccessor(successor);
            await RollbackSafelyAsync(transaction);
            throw;
        }
    }

    public Task<int> RevokeActiveFamilyAsync(
        string userId,
        Guid familyId,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken) =>
        RevokeActiveTokensAsync(
            dbContext.RefreshTokens.Where(token =>
                token.UserId == userId &&
                token.FamilyId == familyId),
            now,
            reason,
            cancellationToken);

    public Task<int> RevokeAllForUserAsync(
        string userId,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken) =>
        RevokeActiveTokensAsync(
            dbContext.RefreshTokens.Where(token => token.UserId == userId),
            now,
            reason,
            cancellationToken);

    private async Task<int> RevokeActiveTokensAsync(
        IQueryable<RefreshToken> scope,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken)
    {
        if (dbContext.Database.CurrentTransaction is not null)
        {
            return await scope
                .Where(token =>
                    token.ConsumedAt == null &&
                    token.RevokedAt == null)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(token => token.RevokedAt, now)
                    .SetProperty(token => token.RevocationReason, reason), cancellationToken);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var rowsAffected = await scope
                .Where(token =>
                    token.ConsumedAt == null &&
                    token.RevokedAt == null)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(token => token.RevokedAt, now)
                    .SetProperty(token => token.RevocationReason, reason), cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return rowsAffected;
        }
        catch
        {
            await RollbackSafelyAsync(transaction);
            throw;
        }
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    private static bool IsDeadlock(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 1205 };

    private static async Task RollbackSafelyAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            // SQL Server may already have rolled back a deadlock victim transaction.
        }
        catch (SqlException)
        {
            // Preserve the original persistence/concurrency error if rollback cannot reach SQL Server.
        }
    }

    private void DetachSuccessor(RefreshToken successor)
    {
        successor.ConsumedAt = null;
        dbContext.Entry(successor).State = EntityState.Detached;
    }
}
