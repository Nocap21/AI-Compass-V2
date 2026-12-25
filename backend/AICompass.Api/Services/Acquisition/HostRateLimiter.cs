using Microsoft.Extensions.DependencyInjection;

namespace AICompass.Api.Services.Acquisition;

public sealed class HostRateLimiter
{
    public const int DefaultMaxEntries = 1024;

    private sealed class HostSlot
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public DateTimeOffset NextAllowedAt { get; set; } = DateTimeOffset.MinValue;
        public DateTimeOffset LastUsedAt { get; set; } = DateTimeOffset.MinValue;
        public int ActiveUsers { get; set; }
    }

    private readonly TimeProvider timeProvider;
    private readonly int maxEntries;
    private readonly Lock sync = new();
    private readonly Dictionary<string, HostSlot> slots = new(StringComparer.OrdinalIgnoreCase);

    [ActivatorUtilitiesConstructor]
    public HostRateLimiter(TimeProvider timeProvider)
        : this(timeProvider, DefaultMaxEntries)
    {
    }

    public HostRateLimiter(TimeProvider timeProvider, int maxEntries)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEntries, 1);
        this.timeProvider = timeProvider;
        this.maxEntries = maxEntries;
    }

    public int TrackedHostCount
    {
        get
        {
            lock (sync)
            {
                return slots.Count;
            }
        }
    }

    public async Task WaitAsync(string host, TimeSpan minDelay, CancellationToken cancellationToken)
    {
        if (minDelay <= TimeSpan.Zero || string.IsNullOrWhiteSpace(host))
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        HostSlot slot;
        List<SemaphoreSlim>? toDispose = null;
        var now = timeProvider.GetUtcNow();

        lock (sync)
        {
            if (!slots.TryGetValue(host, out slot!))
            {
                if (slots.Count >= maxEntries)
                {
                    toDispose = EvictIdleSlotsLocked(slots.Count - maxEntries + 1, now);
                }

                slot = new HostSlot { LastUsedAt = now };
                slots[host] = slot;
            }
            else
            {
                slot.LastUsedAt = now;
            }

            slot.ActiveUsers++;
        }

        DisposeSemaphores(toDispose);

        try
        {
            await slot.Gate.WaitAsync(cancellationToken);
            try
            {
                var currentNow = timeProvider.GetUtcNow();
                if (slot.NextAllowedAt > currentNow)
                {
                    var delay = slot.NextAllowedAt - currentNow;
                    await Task.Delay(delay, timeProvider, cancellationToken);
                    currentNow = timeProvider.GetUtcNow();
                }

                slot.NextAllowedAt = currentNow + minDelay;
            }
            finally
            {
                slot.Gate.Release();
            }
        }
        finally
        {
            List<SemaphoreSlim>? postReleaseDispose = null;
            var releaseNow = timeProvider.GetUtcNow();

            lock (sync)
            {
                slot.ActiveUsers--;
                slot.LastUsedAt = releaseNow;

                if (slots.Count > maxEntries)
                {
                    postReleaseDispose = EvictIdleSlotsLocked(slots.Count - maxEntries, releaseNow);
                }
            }

            DisposeSemaphores(postReleaseDispose);
        }
    }

    private List<SemaphoreSlim>? EvictIdleSlotsLocked(int countToEvict, DateTimeOffset now)
    {
        if (countToEvict <= 0)
        {
            return null;
        }

        List<KeyValuePair<string, HostSlot>>? candidates = null;
        foreach (var entry in slots)
        {
            if (entry.Value.ActiveUsers == 0)
            {
                candidates ??= [];
                candidates.Add(entry);
            }
        }

        if (candidates is null || candidates.Count == 0)
        {
            return null;
        }

        candidates.Sort((a, b) =>
        {
            var aExpired = a.Value.NextAllowedAt <= now;
            var bExpired = b.Value.NextAllowedAt <= now;
            if (aExpired != bExpired)
            {
                return aExpired ? -1 : 1;
            }

            return a.Value.LastUsedAt.CompareTo(b.Value.LastUsedAt);
        });

        var evicted = new List<SemaphoreSlim>(Math.Min(countToEvict, candidates.Count));
        for (var i = 0; i < candidates.Count && evicted.Count < countToEvict; i++)
        {
            var key = candidates[i].Key;
            if (slots.Remove(key, out var removed))
            {
                evicted.Add(removed.Gate);
            }
        }

        return evicted;
    }

    private static void DisposeSemaphores(List<SemaphoreSlim>? semaphores)
    {
        if (semaphores is null)
        {
            return;
        }

        foreach (var semaphore in semaphores)
        {
            semaphore.Dispose();
        }
    }
}
