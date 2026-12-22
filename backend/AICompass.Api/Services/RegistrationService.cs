using System.Data;
using System.Security.Cryptography;
using System.Text;
using AICompass.Api.Authorization;
using AICompass.Api.Data;
using AICompass.Api.Email;
using AICompass.Api.Models;
using AICompass.Api.Contracts;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AICompass.Api.Services;

public enum RegistrationStatus
{
    Accepted,
    Invalid,
    Unavailable,
}

public sealed record RegistrationResult(RegistrationStatus Status, IReadOnlyList<IdentityError>? Errors = null);

public interface IRegistrationService
{
    Task<RegistrationResult> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken);
}

public sealed class RegistrationService(
    AICompassDbContext dbContext,
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole> roleManager,
    IEmailConfirmationMessageFactory confirmationMessageFactory,
    IEmailOutboxQueue outboxQueue,
    TimeProvider timeProvider,
    ILogger<RegistrationService> logger) : IRegistrationService
{
    public async Task<RegistrationResult> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken)
    {
        IDbContextTransaction? transaction = null;
        try
        {
            transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var email = request.Email.Trim();
            if (!await AcquireRegistrationLockAsync(email, cancellationToken))
            {
                await transaction.RollbackAsync(cancellationToken);
                logger.LogWarning("Registration could not acquire the normalized-email transaction lock.");
                return new RegistrationResult(RegistrationStatus.Accepted);
            }

            if (!await roleManager.RoleExistsAsync(ApplicationRoles.User))
            {
                await transaction.RollbackAsync(cancellationToken);
                logger.LogError("Registration is unavailable because the User role is not provisioned.");
                return new RegistrationResult(RegistrationStatus.Accepted);
            }

            var user = new ApplicationUser
            {
                FullName = request.FullName.Trim(),
                Email = email,
                UserName = email,
                EmailConfirmed = false,
            };

            var createResult = await userManager.CreateAsync(user, request.Password);
            if (!createResult.Succeeded)
            {
                await transaction.RollbackAsync(cancellationToken);
                return createResult.Errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName")
                    ? new RegistrationResult(RegistrationStatus.Accepted)
                    : new RegistrationResult(RegistrationStatus.Invalid, createResult.Errors.ToArray());
            }

            var roleResult = await userManager.AddToRoleAsync(user, ApplicationRoles.User);
            if (!roleResult.Succeeded)
            {
                await transaction.RollbackAsync(cancellationToken);
                logger.LogError("Registration role assignment failed.");
                return new RegistrationResult(RegistrationStatus.Accepted);
            }

            var message = await confirmationMessageFactory.CreateAsync(user);
            await outboxQueue.EnqueueAsync(message, "EmailConfirmation", timeProvider.GetUtcNow(), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new RegistrationResult(RegistrationStatus.Accepted);
        }
        catch (DbUpdateException exception) when (IsExpectedIdentityDuplicate(exception))
        {
            await RollbackSafelyAsync(transaction, CancellationToken.None);
            return new RegistrationResult(RegistrationStatus.Accepted);
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
        {
            await RollbackSafelyAsync(transaction, CancellationToken.None);
            logger.LogError("An unexpected unique constraint collision occurred during registration.");
            return new RegistrationResult(RegistrationStatus.Accepted);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await RollbackSafelyAsync(transaction, CancellationToken.None);
            throw;
        }
        catch (Exception)
        {
            await RollbackSafelyAsync(transaction, CancellationToken.None);
            logger.LogError("Registration transaction failed.");
            return new RegistrationResult(RegistrationStatus.Accepted);
        }
        finally
        {
            if (transaction is not null)
                await transaction.DisposeAsync();
        }
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    private static bool IsExpectedIdentityDuplicate(DbUpdateException exception)
    {
        if (exception.InnerException is not SqlException { Number: 2601 or 2627 } sqlException)
            return false;

        // Inspect the provider error in memory but never log it; SQL Server includes duplicate values in it.
        return sqlException.Errors.Cast<SqlError>().Any(error =>
            error.Message.Contains("EmailIndex", StringComparison.OrdinalIgnoreCase) ||
            error.Message.Contains("UserNameIndex", StringComparison.OrdinalIgnoreCase));
    }

    private async Task<bool> AcquireRegistrationLockAsync(string email, CancellationToken cancellationToken)
    {
        var normalizedEmail = userManager.NormalizeEmail(email)
            ?? throw new InvalidOperationException("The registration email could not be normalized.");
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedEmail)));
        var connection = (SqlConnection)dbContext.Database.GetDbConnection();
        await dbContext.Database.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.Transaction = (SqlTransaction?)dbContext.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock
                @Resource = @Resource,
                @LockMode = 'Exclusive',
                @LockOwner = 'Transaction',
                @LockTimeout = 10000;
            SELECT @result;
            """;
        command.Parameters.Add(new SqlParameter("@Resource", SqlDbType.NVarChar, 255)
        {
            Value = "AICompass:Register:" + digest,
        });
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is int lockResult && lockResult >= 0;
    }

    private static async Task RollbackSafelyAsync(
        IDbContextTransaction? transaction,
        CancellationToken cancellationToken)
    {
        if (transaction is null) return;
        try
        {
            await transaction.RollbackAsync(cancellationToken);
        }
        catch (Exception)
        {
            // Preserve the original registration failure and avoid logging database details.
        }
    }
}
