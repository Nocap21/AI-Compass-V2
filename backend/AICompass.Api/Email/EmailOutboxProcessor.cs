using System.Net.Sockets;
using System.Security.Cryptography;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;

namespace AICompass.Api.Email;

public sealed class EmailOutboxProcessor(
    EmailOutboxStore store,
    IServiceScopeFactory scopeFactory,
    EmailOutboxQueue queue,
    IEmailSender sender,
    IOptions<EmailOutboxOptions> options,
    TimeProvider timeProvider,
    ILogger<EmailOutboxProcessor> logger)
{
    public async Task<int> ProcessBatchAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var messages = await store.ClaimBatchAsync(settings.BatchSize, settings.MaximumAttempts,
            timeProvider.GetUtcNow(), settings.ProcessingLease, cancellationToken);

        await Parallel.ForEachAsync(messages, new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = Math.Max(1, settings.BatchSize),
        }, async (message, token) => await ProcessMessageAsync(message, settings, token));

        await store.PurgeCompletedAsync(timeProvider.GetUtcNow(), settings.BatchSize, cancellationToken);

        return messages.Count;
    }

    private async ValueTask ProcessMessageAsync(
        ClaimedEmailOutboxMessage message,
        EmailOutboxOptions settings,
        CancellationToken cancellationToken)
    {
        try
        {
            var email = queue.Unprotect(message);
            using var deliveryCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deliveryCancellation.CancelAfter(settings.DeliveryTimeout);
            await sender.SendAsync(email, deliveryCancellation.Token);

            await using var updateScope = scopeFactory.CreateAsyncScope();
            var messageStore = updateScope.ServiceProvider.GetRequiredService<EmailOutboxStore>();
            await messageStore.MarkSentAsync(message.Id, message.ClaimId, timeProvider.GetUtcNow(), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsPermanentFailure(exception))
        {
            var summary = BuildSafeSummary("Permanent delivery failure", exception);
            await using var updateScope = scopeFactory.CreateAsyncScope();
            var messageStore = updateScope.ServiceProvider.GetRequiredService<EmailOutboxStore>();
            await messageStore.MarkPermanentFailedAsync(message.Id, message.ClaimId, timeProvider.GetUtcNow(),
                summary, cancellationToken);
            logger.LogWarning("Email outbox permanent failure. MessageId={MessageId}, Attempt={AttemptCount}, Reason={ExceptionType}",
                message.Id, message.AttemptCount, exception.GetType().Name);
        }
        catch (Exception exception) when (IsTransientFailure(exception, cancellationToken))
        {
            var delay = GetRetryDelay(settings, message.AttemptCount);
            var summary = BuildSafeSummary("Delivery failed", exception);
            await using var updateScope = scopeFactory.CreateAsyncScope();
            var messageStore = updateScope.ServiceProvider.GetRequiredService<EmailOutboxStore>();
            await messageStore.MarkFailedOrRetryAsync(message, settings.MaximumAttempts, timeProvider.GetUtcNow(),
                delay, summary, cancellationToken);
            logger.LogWarning("Email outbox transient delivery failure. MessageId={MessageId}, Attempt={AttemptCount}, Reason={ExceptionType}",
                message.Id, message.AttemptCount, exception.GetType().Name);
        }
    }

    internal static bool IsPermanentFailure(Exception exception) =>
        exception is EmailDeliveryNotConfiguredException or
            FormatException or
            CryptographicException or
            AuthenticationException ||
        (exception is SmtpCommandException smtpEx && (int)smtpEx.StatusCode is >= 500 and < 600);

    internal static bool IsTransientFailure(Exception exception, CancellationToken hostCancellationToken) =>
        (exception is OperationCanceledException && !hostCancellationToken.IsCancellationRequested) ||
        exception is TimeoutException or
            IOException or
            SocketException or
            SmtpProtocolException or
            ServiceNotConnectedException or
            ServiceNotAuthenticatedException ||
        (exception is SmtpCommandException smtpEx && (int)smtpEx.StatusCode is < 500 or >= 600);

    private static string BuildSafeSummary(string prefix, Exception exception)
    {
        var exceptionType = exception.GetType().Name;
        var summary = $"{prefix} ({exceptionType}).";
        return summary.Length <= 256 ? summary : summary[..256];
    }

    private static TimeSpan GetRetryDelay(EmailOutboxOptions settings, int attemptCount)
    {
        var multiplier = Math.Pow(2, Math.Clamp(attemptCount - 1, 0, 30));
        var ticks = Math.Min(settings.MaximumRetryDelay.Ticks, settings.InitialRetryDelay.Ticks * multiplier);
        return TimeSpan.FromTicks(Math.Max(1, (long)ticks));
    }
}
