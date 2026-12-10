using Microsoft.Extensions.Options;
using SkillMatch.Infrastructure.Configuration;

namespace SkillMatch.Infrastructure.Extraction;

/// <summary>
/// Per-process usage controls: at most one extraction in flight, and at most <see cref="AnthropicOptions.MaxAttemptsPerHour"/>
/// outbound provider attempts in any rolling hour. Every attempt counts, including failures, timeouts and cancellations.
/// State is in memory: it resets when the API restarts and is not a durable or account-wide spending cap.
/// </summary>
public sealed class ExtractionGate(IOptions<AnthropicOptions> options, TimeProvider timeProvider) : IDisposable
{
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);
    private readonly SemaphoreSlim _inFlight = new(1, 1);
    private readonly Queue<DateTimeOffset> _attempts = new();
    private readonly Lock _lock = new();

    /// <summary>Tries to become the single in-flight extraction without waiting.</summary>
    public bool TryEnter() => _inFlight.Wait(0);

    public void Exit() => _inFlight.Release();

    /// <summary>Records one outbound attempt if the hourly cap allows it; otherwise returns the seconds until a slot frees.</summary>
    public bool TryReserveAttempt(out int retryAfterSeconds)
    {
        lock (_lock)
        {
            var now = timeProvider.GetUtcNow();
            Prune(now);
            if (_attempts.Count >= options.Value.MaxAttemptsPerHour)
            {
                retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((_attempts.Peek() + Window - now).TotalSeconds));
                return false;
            }

            _attempts.Enqueue(now);
            retryAfterSeconds = 0;
            return true;
        }
    }

    /// <summary>Attempts recorded in the current rolling hour.</summary>
    public int AttemptsInLastHour
    {
        get
        {
            lock (_lock)
            {
                Prune(timeProvider.GetUtcNow());
                return _attempts.Count;
            }
        }
    }

    private void Prune(DateTimeOffset now)
    {
        while (_attempts.Count > 0 && _attempts.Peek() + Window <= now)
        {
            _attempts.Dequeue();
        }
    }

    public void Dispose() => _inFlight.Dispose();
}
