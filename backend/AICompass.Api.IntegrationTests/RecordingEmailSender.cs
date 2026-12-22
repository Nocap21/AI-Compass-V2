using System.Collections.Concurrent;
using AICompass.Api.Email;
using AICompass.Api.Models;

namespace AICompass.Api.IntegrationTests;

public sealed class RecordingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> sentMessages = new();
    private readonly ConcurrentDictionary<string, int> sentCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, int> inFlight = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, int> maxInFlight = new(StringComparer.OrdinalIgnoreCase);
    private int failuresRemaining;

    public IReadOnlyList<EmailMessage> SentMessages => sentMessages.ToArray();
    public TimeSpan DeliveryDelay { get; set; }

    public void FailNextSends(int count) => Interlocked.Exchange(ref failuresRemaining, count);

    public int GetSentCount(string recipient) => sentCounts.TryGetValue(recipient, out var count) ? count : 0;

    public int GetMaximumConcurrentSends(string recipient) => maxInFlight.TryGetValue(recipient, out var count) ? count : 0;

    public async Task WaitForInFlightAsync(string recipient, TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (inFlight.TryGetValue(recipient, out var count) && count > 0) return;
            await Task.Delay(TimeSpan.FromMilliseconds(10));
        }
        throw new TimeoutException("The integration-test email sender did not begin the expected delivery.");
    }

    public async Task<EmailMessage> WaitForMessageAsync(string recipient, TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var message = sentMessages.FirstOrDefault(item =>
                string.Equals(item.To, recipient, StringComparison.OrdinalIgnoreCase));
            if (message is not null) return message;
            await Task.Delay(TimeSpan.FromMilliseconds(25));
        }
        throw new TimeoutException("The integration-test email sender did not receive the expected message.");
    }

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        return SendCoreAsync(message, cancellationToken);
    }

    private async Task SendCoreAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        while (true)
        {
            var remaining = Volatile.Read(ref failuresRemaining);
            if (remaining <= 0) break;
            if (Interlocked.CompareExchange(ref failuresRemaining, remaining - 1, remaining) == remaining)
                throw new InvalidOperationException("Configured test email delivery failure.");
        }

        var concurrent = inFlight.AddOrUpdate(message.To, 1, static (_, count) => count + 1);
        maxInFlight.AddOrUpdate(message.To, concurrent, (_, count) => Math.Max(count, concurrent));
        try
        {
            if (DeliveryDelay > TimeSpan.Zero) await Task.Delay(DeliveryDelay, cancellationToken);
            sentMessages.Enqueue(message);
            sentCounts.AddOrUpdate(message.To, 1, static (_, count) => count + 1);
        }
        finally
        {
            inFlight.AddOrUpdate(message.To, 0, static (_, count) => Math.Max(0, count - 1));
        }
    }
}

public sealed class RegistrationMessageFactoryFailureSwitch
{
    private int failNext;

    public void FailNextMessagePreparation() => Interlocked.Exchange(ref failNext, 1);

    public bool ConsumeFailure() => Interlocked.Exchange(ref failNext, 0) == 1;
}

public sealed class IntegrationTestEmailConfirmationMessageFactory(
    EmailConfirmationMessageFactory actual,
    RegistrationMessageFactoryFailureSwitch failureSwitch) : IEmailConfirmationMessageFactory
{
    public Task<EmailMessage> CreateAsync(ApplicationUser user)
    {
        if (failureSwitch.ConsumeFailure())
            throw new InvalidOperationException("Configured integration-test preparation failure.");
        return actual.CreateAsync(user);
    }
}

public sealed class OutboxPersistenceFailureSwitch
{
    private int failNext;

    public void FailNextAfterPersistence() => Interlocked.Exchange(ref failNext, 1);

    public bool ConsumeFailure() => Interlocked.Exchange(ref failNext, 0) == 1;
}

public sealed class IntegrationTestEmailOutboxQueue(
    EmailOutboxQueue actual,
    OutboxPersistenceFailureSwitch failureSwitch) : IEmailOutboxQueue
{
    public async Task EnqueueAsync(EmailMessage message, string messageType, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await actual.EnqueueAsync(message, messageType, now, cancellationToken);
        if (failureSwitch.ConsumeFailure())
            throw new InvalidOperationException("Configured integration-test post-persistence failure.");
    }
}
