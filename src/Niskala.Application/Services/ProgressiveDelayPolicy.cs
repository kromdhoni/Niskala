using Niskala.Domain.Contracts;

namespace Niskala.Application.Services;

/// <summary>
/// In-memory progressive delay for failed credential attempts (password and recovery share one counter).
/// This is a UI throttle, not a substitute for offline key hardening.
/// </summary>
public sealed class ProgressiveDelayPolicy
{
    // Index = consecutive failures; index 0 is the "no delay" state, index 6+ is the cap.
    private static readonly TimeSpan[] Delays =
    {
        TimeSpan.Zero,
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4),
        TimeSpan.FromSeconds(8),
        TimeSpan.FromSeconds(16),
        TimeSpan.FromSeconds(30),
    };

    private readonly IClock _clock;
    private readonly object _gate = new();

    private int _consecutiveFailures;
    private DateTime? _lastFailureUtc;

    public ProgressiveDelayPolicy()
        : this(new SystemClock())
    {
    }

    public ProgressiveDelayPolicy(IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _clock = clock;
    }

    public int ConsecutiveFailures
    {
        get
        {
            lock (_gate)
            {
                return _consecutiveFailures;
            }
        }
    }

    /// <summary>
    /// Returns the delay owed after <paramref name="consecutiveFailures"/> failures:
    /// 0, 1, 2, 4, 8, 16, then 30 seconds (cap).
    /// </summary>
    public TimeSpan DelayFor(int consecutiveFailures)
    {
        if (consecutiveFailures <= 0)
        {
            return TimeSpan.Zero;
        }

        var index = Math.Min(consecutiveFailures, Delays.Length - 1);
        return Delays[index];
    }

    public void RecordFailure()
    {
        lock (_gate)
        {
            _consecutiveFailures++;
            _lastFailureUtc = _clock.UtcNow;
        }
    }

    public void RecordSuccess()
    {
        lock (_gate)
        {
            _consecutiveFailures = 0;
            _lastFailureUtc = null;
        }
    }

    /// <summary>
    /// Remaining delay measured at <paramref name="utcNow"/>; never negative.
    /// </summary>
    public TimeSpan RemainingDelay(DateTime utcNow)
    {
        lock (_gate)
        {
            if (_consecutiveFailures <= 0 || _lastFailureUtc is null)
            {
                return TimeSpan.Zero;
            }

            var elapsed = utcNow - _lastFailureUtc.Value;
            if (elapsed < TimeSpan.Zero)
            {
                elapsed = TimeSpan.Zero;
            }

            var remaining = DelayFor(_consecutiveFailures) - elapsed;
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }
    }

    /// <summary>
    /// Remaining delay at the injected clock's current time.
    /// </summary>
    public TimeSpan RemainingDelay() => RemainingDelay(_clock.UtcNow);
}
