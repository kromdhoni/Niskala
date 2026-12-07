using Niskala.Application.Services;

namespace Niskala.UnitTests;

public sealed class IdleLockTests
{
    private static readonly DateTime Start = new(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void IdleLock_DefaultsTo5m_TriggersAtBoundary()
    {
        var idle = new IdleLockController();

        Assert.Equal(TimeSpan.FromMinutes(5), idle.Timeout);

        idle.Touch(Start);

        Assert.False(idle.ShouldLock(Start));
        Assert.False(idle.ShouldLock(Start.AddMinutes(5).AddTicks(-1)));
        Assert.True(idle.ShouldLock(Start.AddMinutes(5)));
        Assert.True(idle.ShouldLock(Start.AddMinutes(5).AddSeconds(1)));
    }

    [Fact]
    public void Touch_ResetsIdleTimer()
    {
        var idle = new IdleLockController();
        idle.Touch(Start);

        Assert.False(idle.ShouldLock(Start.AddMinutes(4)));
        idle.Touch(Start.AddMinutes(4));
        Assert.False(idle.ShouldLock(Start.AddMinutes(8)));
        Assert.True(idle.ShouldLock(Start.AddMinutes(9)));
    }

    [Fact]
    public void ShouldLock_BeforeAnyTouch_IsFalse()
    {
        var idle = new IdleLockController();

        Assert.False(idle.ShouldLock(Start.AddYears(1)));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(1, 1)]
    [InlineData(10, 10)]
    [InlineData(30, 30)]
    [InlineData(31, 30)]
    [InlineData(120, 30)]
    public void Timeout_Clamps_1to30(int requestedMinutes, int expectedMinutes)
    {
        var idle = new IdleLockController
        {
            Timeout = TimeSpan.FromMinutes(requestedMinutes),
        };

        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), idle.Timeout);
    }

    [Fact]
    public void Timeout_SubMinute_ClampsToOneMinute()
    {
        var idle = new IdleLockController
        {
            Timeout = TimeSpan.FromSeconds(30),
        };

        Assert.Equal(TimeSpan.FromMinutes(1), idle.Timeout);
    }
}
