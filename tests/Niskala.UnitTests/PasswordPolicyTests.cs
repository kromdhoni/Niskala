using Niskala.Security.Authentication;

namespace Niskala.UnitTests;

public sealed class PasswordPolicyTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(10, false)]
    [InlineData(11, false)]
    [InlineData(12, true)]
    [InlineData(13, true)]
    [InlineData(64, true)]
    public void Policy_RejectsShort(int length, bool expected)
    {
        var password = new string('a', length);

        Assert.Equal(expected, PasswordPolicy.IsAcceptable(password));
    }

    [Fact]
    public void Policy_Null_IsRejected()
    {
        Assert.False(PasswordPolicy.IsAcceptable(null!));
    }

    [Fact]
    public void Policy_DoesNotTrimInput()
    {
        Assert.False(PasswordPolicy.IsAcceptable("   short   "));
        Assert.True(PasswordPolicy.IsAcceptable("            "));
    }
}
