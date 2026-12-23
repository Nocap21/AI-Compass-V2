using System.Collections.Concurrent;

namespace AICompass.Api.Services.Acquisition;

public sealed class HostRateLimiter(TimeProvider timeProvider)
{
    private sealed class HostSlot
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public DateTimeOffset NextAllowedAt { get; set; } = DateTimeOffset.MinValue;
    }

    private readonly ConcurrentDictionary<string, HostSlot> slots = new(StringComparer.OrdinalIgnoreCase);

    public async Task WaitAsync(string host, TimeSpan minDelay, CancellationToken cancellationToken)
    {
        if (minDelay <= TimeSpan.Zero || string.IsNullOrWhiteSpace(host))
        {
            return;
        }

        var slot = slots.GetOrAdd(host, _ => new HostSlot());
        await slot.Gate.WaitAsync(cancellationToken);
        try
        {
            var now = timeProvider.GetUtcNow();
            if (slot.NextAllowedAt > now)
            {
                var delay = slot.NextAllowedAt - now;
                await Task.Delay(delay, timeProvider, cancellationToken);
                now = timeProvider.GetUtcNow();
            }

            slot.NextAllowedAt = now + minDelay;
        }
        finally
        {
            slot.Gate.Release();
        }
    }
}
