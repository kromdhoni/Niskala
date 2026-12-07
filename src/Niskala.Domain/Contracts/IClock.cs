namespace Niskala.Domain.Contracts;

/// <summary>
/// Supplies the current UTC time. Injected so time-dependent behavior is testable.
/// </summary>
public interface IClock
{
    DateTime UtcNow { get; }
}

/// <summary>
/// Default <see cref="IClock"/> backed by the system clock.
/// </summary>
public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}
