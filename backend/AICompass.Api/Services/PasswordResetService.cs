using System.Data;
using System.Security.Cryptography;
using System.Text;
using AICompass.Api.Contracts;
using AICompass.Api.Data;
using AICompass.Api.Email;
using AICompass.Api.Models;
using AICompass.Api.Services.RefreshTokens;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AICompass.Api.Services;

public enum PasswordResetOutcome
{
    Succeeded,
    InvalidToken,
    ValidationFailed,
}

public sealed record PasswordResetExecutionResult(
    PasswordResetOutcome Outcome,
    IReadOnlyList<IdentityError>? Errors = null);

public interface IPasswordResetService
{
    Task<RegistrationResult> RequestResetAsync(ForgotPasswordRequest request, CancellationToken cancellationToken);

    Task<PasswordResetExecutionResult> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken);
}

public sealed class PasswordResetService(
    AICompassDbContext dbContext,
    UserManager<ApplicationUser> userManager,
    IPasswordResetMessageFactory resetMessageFactory,
    IEmailOutboxQueue outboxQueue,
    IRefreshTokenService refreshTokenService,
    TimeProvider timeProvider,
    ILogger<PasswordResetService> logger) : IPasswordResetService
{
    public async Task<RegistrationResult> RequestResetAsync(
        ForgotPasswordRequest request,
        CancellationToken cancellationToken)
    {
        IDbContextTransaction? transaction = null;
        try
        {
            transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var email = request.Email.Trim();
            if (!await AcquireResetLockAsync(email, cancellationToken))
            {
                await transaction.RollbackAsync(cancellationToken);
                logger.LogWarning("Password reset request could not acquire the normalized-email transaction lock.");
                return new RegistrationResult(RegistrationStatus.Accepted);
            }

            var user = await userManager.FindByEmailAsync(email);
            if (user is null || !user.EmailConfirmed || string.IsNullOrWhiteSpace(user.Email))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new RegistrationResult(RegistrationStatus.Accepted);
            }

            var hasPendingReset = await dbContext.EmailOutboxMessages
                .AsNoTracking()
                .AnyAsync(message =>
                    message.Recipient == user.Email &&
                    message.MessageType == "PasswordReset" &&
                    (message.Status == EmailOutboxStatus.Pending || message.Status == EmailOutboxStatus.Processing),
                    cancellationToken);

            if (hasPendingReset)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new RegistrationResult(RegistrationStatus.Accepted);
            }

            var message = await resetMessageFactory.CreateAsync(user);
            await outboxQueue.EnqueueAsync(message, "PasswordReset", timeProvider.GetUtcNow(), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new RegistrationResult(RegistrationStatus.Accepted);
        }
        catch (OperationCanceledException)
        {
            await RollbackSafelyAsync(transaction, CancellationToken.None);
            throw;
        }
        catch (Exception)
        {
            await RollbackSafelyAsync(transaction, CancellationToken.None);
            logger.LogError("An unexpected error occurred while processing a password reset request.");
            return new RegistrationResult(RegistrationStatus.Accepted);
        }
        finally
        {
            if (transaction is not null)
                await transaction.DisposeAsync();
        }
    }

    public async Task<PasswordResetExecutionResult> ResetPasswordAsync(
        ResetPasswordRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IDbContextTransaction? transaction = null;
        try
        {
            transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

            var user = await userManager.FindByIdAsync(request.UserId.Trim());
            if (user is null || !user.EmailConfirmed)
            {
                await RollbackSafelyAsync(transaction, CancellationToken.None);
                return new PasswordResetExecutionResult(PasswordResetOutcome.InvalidToken);
            }

            var result = await userManager.ResetPasswordAsync(user, request.Token.Trim(), request.NewPassword);
            if (!result.Succeeded)
            {
                await RollbackSafelyAsync(transaction, CancellationToken.None);
                var passwordErrors = result.Errors
                    .Where(error => error.Code.StartsWith("Password", StringComparison.Ordinal))
                    .ToArray();

                if (passwordErrors.Length > 0 && passwordErrors.Length == result.Errors.Count())
                {
                    return new PasswordResetExecutionResult(PasswordResetOutcome.ValidationFailed, passwordErrors);
                }

                return new PasswordResetExecutionResult(PasswordResetOutcome.InvalidToken);
            }

            await refreshTokenService.RevokeAllForUserAsync(user.Id, "PasswordReset", cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new PasswordResetExecutionResult(PasswordResetOutcome.Succeeded);
        }
        catch (Exception)
        {
            await RollbackSafelyAsync(transaction, CancellationToken.None);
            throw;
        }
        finally
        {
            if (transaction is not null)
                await transaction.DisposeAsync();
        }
    }

    private async Task<bool> AcquireResetLockAsync(string email, CancellationToken cancellationToken)
    {
        var normalizedEmail = userManager.NormalizeEmail(email) ?? email.ToUpperInvariant();
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedEmail));
        var resource = $"AICompass:PasswordReset:{Convert.ToHexString(digest)}";

        var connection = (SqlConnection)dbContext.Database.GetDbConnection();
        var transaction = (SqlTransaction)dbContext.Database.CurrentTransaction!.GetDbTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 5000;";
        command.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = resource });
        var resultParameter = command.Parameters.Add(new SqlParameter("@result", SqlDbType.Int) { Direction = ParameterDirection.Output });
        await command.ExecuteNonQueryAsync(cancellationToken);
        return resultParameter.Value is int resultCode && resultCode >= 0;
    }

    private static async Task RollbackSafelyAsync(IDbContextTransaction? transaction, CancellationToken cancellationToken)
    {
        if (transaction is null) return;
        try
        {
            await transaction.RollbackAsync(cancellationToken);
        }
        catch
        {
            // Ignore secondary rollback failures when the underlying transaction already aborted.
        }
    }
}
