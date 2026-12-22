using Microsoft.Extensions.Options;

namespace AICompass.Api.Email;

public sealed class EmailOutboxProcessor(
    EmailOutboxStore store,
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
            await store.MarkSentAsync(message.Id, message.ClaimId, timeProvider.GetUtcNow(), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            var delay = GetRetryDelay(settings, message.AttemptCount);
            var exceptionType = exception.GetType().Name;
            var safeSummary = $"Delivery failed ({exceptionType[..Math.Min(exceptionType.Length, 220)]}).";
            await store.MarkFailedOrRetryAsync(message, settings.MaximumAttempts, timeProvider.GetUtcNow(),
                delay, safeSummary, cancellationToken);
            logger.LogWarning("Email outbox delivery failed. MessageId={MessageId}, Attempt={AttemptCount}",
                message.Id, message.AttemptCount);
        }
    }

    private static TimeSpan GetRetryDelay(EmailOutboxOptions settings, int attemptCount)
    {
        var multiplier = Math.Pow(2, Math.Clamp(attemptCount - 1, 0, 30));
        var ticks = Math.Min(settings.MaximumRetryDelay.Ticks, settings.InitialRetryDelay.Ticks * multiplier);
        return TimeSpan.FromTicks(Math.Max(1, (long)ticks));
    }
}
