namespace Niskala.Application.Services;

/// <summary>
/// Pure idle-lock decision logic. The Desktop layer drives it with a timer and calls
/// <see cref="Touch"/> on user activity.
/// </summary>
public sealed class IdleLockController
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan MinimumTimeout = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan MaximumTimeout = TimeSpan.FromMinutes(30);

    private TimeSpan _timeout = DefaultTimeout;
    private DateTime? _lastTouchUtc;

    /// <summary>
    /// Inactivity timeout, clamped to [1, 30] minutes.
    /// </summary>
    public TimeSpan Timeout
    {
        get => _timeout;
        set => _timeout = Clamp(value);
    }

    /// <summary>
    /// <see langword="true"/> once the idle timeout has elapsed since the last <see cref="Touch"/>.
    /// Returns <see langword="false"/> before the first touch.
    /// </summary>
    public bool ShouldLock(DateTime utcNow)
    {
        if (_lastTouchUtc is null)
        {
            return false;
        }

        return utcNow - _lastTouchUtc.Value >= _timeout;
    }

    /// <summary>
    /// Records user activity, resetting the idle timer.
    /// </summary>
    public void Touch(DateTime utcNow)
    {
        _lastTouchUtc = utcNow;
    }

    private static TimeSpan Clamp(TimeSpan value)
    {
        if (value < MinimumTimeout)
        {
            return MinimumTimeout;
        }

        if (value > MaximumTimeout)
        {
            return MaximumTimeout;
        }

        return value;
    }
}
