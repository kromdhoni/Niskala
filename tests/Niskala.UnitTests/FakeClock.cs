using Niskala.Domain.Contracts;

namespace Niskala.UnitTests;

internal sealed class FakeClock : IClock
{
    public FakeClock(DateTime utcNow)
    {
        UtcNow = utcNow;
    }

    public DateTime UtcNow { get; set; }

    public void Advance(TimeSpan delta)
    {
        UtcNow += delta;
    }
}
