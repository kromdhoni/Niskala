using Niskala.Application.Services;

namespace Niskala.UnitTests;

public sealed class DelayPolicyTests
{
    private static readonly DateTime Start = new(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(4, 8)]
    [InlineData(5, 16)]
    [InlineData(6, 30)]
    [InlineData(7, 30)]
    [InlineData(100, 30)]
    [InlineData(-1, 0)]
    public void DelayFor_MatchesSchedule(int failures, int seconds)
    {
        var policy = new ProgressiveDelayPolicy(new FakeClock(Start));

        Assert.Equal(TimeSpan.FromSeconds(seconds), policy.DelayFor(failures));
    }

    [Fact]
    public void RecordFailure_Increments_And_RecordSuccessResets()
    {
        var policy = new ProgressiveDelayPolicy(new FakeClock(Start));

        Assert.Equal(0, policy.ConsecutiveFailures);
        policy.RecordFailure();
        policy.RecordFailure();
        Assert.Equal(2, policy.ConsecutiveFailures);

        policy.RecordSuccess();

        Assert.Equal(0, policy.ConsecutiveFailures);
        Assert.Equal(TimeSpan.Zero, policy.RemainingDelay());
    }

    [Fact]
    public void RemainingDelay_CountsDown_AndExpires()
    {
        var clock = new FakeClock(Start);
        var policy = new ProgressiveDelayPolicy(clock);
        policy.RecordFailure();

        Assert.Equal(TimeSpan.FromSeconds(1), policy.RemainingDelay());
        Assert.Equal(TimeSpan.FromSeconds(1), policy.RemainingDelay(Start));

        clock.Advance(TimeSpan.FromMilliseconds(400));
        Assert.Equal(TimeSpan.FromMilliseconds(600), policy.RemainingDelay());

        clock.Advance(TimeSpan.FromMilliseconds(600));
        Assert.Equal(TimeSpan.Zero, policy.RemainingDelay());

        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(TimeSpan.Zero, policy.RemainingDelay());
    }

    [Fact]
    public void RemainingDelay_UsesLastFailure()
    {
        var clock = new FakeClock(Start);
        var policy = new ProgressiveDelayPolicy(clock);

        policy.RecordFailure();
        clock.Advance(TimeSpan.FromSeconds(2));
        policy.RecordFailure();

        Assert.Equal(2, policy.ConsecutiveFailures);
        Assert.Equal(TimeSpan.FromSeconds(2), policy.RemainingDelay());

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(TimeSpan.FromSeconds(1), policy.RemainingDelay());
    }

    [Fact]
    public void RemainingDelay_NoFailures_IsZero()
    {
        var policy = new ProgressiveDelayPolicy(new FakeClock(Start));

        Assert.Equal(TimeSpan.Zero, policy.RemainingDelay());
        Assert.Equal(TimeSpan.Zero, policy.RemainingDelay(Start.AddYears(1)));
    }

    [Fact]
    public void RemainingDelay_ClockRunningBackwards_DoesNotGrow()
    {
        var clock = new FakeClock(Start);
        var policy = new ProgressiveDelayPolicy(clock);
        policy.RecordFailure();

        Assert.Equal(TimeSpan.FromSeconds(1), policy.RemainingDelay(Start.AddSeconds(-10)));
    }
}
