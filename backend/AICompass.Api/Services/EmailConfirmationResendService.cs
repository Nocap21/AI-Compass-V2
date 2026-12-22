using System.Data;
using System.Security.Cryptography;
using System.Text;
using AICompass.Api.Contracts;
using AICompass.Api.Data;
using AICompass.Api.Email;
using AICompass.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AICompass.Api.Services;

public interface IEmailConfirmationResendService
{
    Task<RegistrationResult> ResendAsync(ResendConfirmationRequest request, CancellationToken cancellationToken);
}

public sealed class EmailConfirmationResendService(
    AICompassDbContext dbContext,
    UserManager<ApplicationUser> userManager,
    IEmailConfirmationMessageFactory confirmationMessageFactory,
    IEmailOutboxQueue outboxQueue,
    TimeProvider timeProvider,
    ILogger<EmailConfirmationResendService> logger) : IEmailConfirmationResendService
{
    public async Task<RegistrationResult> ResendAsync(ResendConfirmationRequest request, CancellationToken cancellationToken)
    {
        IDbContextTransaction? transaction = null;
        try
        {
            transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var email = request.Email.Trim();
            if (!await AcquireResendLockAsync(email, cancellationToken))
            {
                await transaction.RollbackAsync(cancellationToken);
                logger.LogWarning("Confirmation resend could not acquire the normalized-email transaction lock.");
                return new RegistrationResult(RegistrationStatus.Accepted);
            }

            var user = await userManager.FindByEmailAsync(email);
            if (user is null || user.EmailConfirmed || string.IsNullOrWhiteSpace(user.Email))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new RegistrationResult(RegistrationStatus.Accepted);
            }

            var hasPendingConfirmation = await dbContext.EmailOutboxMessages
                .AsNoTracking()
                .AnyAsync(message =>
                    message.Recipient == user.Email &&
                    message.MessageType == "EmailConfirmation" &&
                    (message.Status == EmailOutboxStatus.Pending || message.Status == EmailOutboxStatus.Processing),
                    cancellationToken);

            if (hasPendingConfirmation)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new RegistrationResult(RegistrationStatus.Accepted);
            }

            var message = await confirmationMessageFactory.CreateAsync(user);
            await outboxQueue.EnqueueAsync(message, "EmailConfirmation", timeProvider.GetUtcNow(), cancellationToken);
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
            logger.LogError("An unexpected error occurred while processing confirmation resend.");
            return new RegistrationResult(RegistrationStatus.Accepted);
        }
    }

    private async Task<bool> AcquireResendLockAsync(string email, CancellationToken cancellationToken)
    {
        var normalizedEmail = userManager.NormalizeEmail(email) ?? email.ToUpperInvariant();
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedEmail));
        var resource = $"AICompass:EmailResend:{Convert.ToHexString(digest)}";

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
