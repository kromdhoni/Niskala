using System.Security.Cryptography;
using Niskala.Security.KeyDerivation;

namespace Niskala.UnitTests;

public sealed class Argon2Tests
{
    private const uint MemoryKiB = 4096;
    private const uint Iterations = 2;
    private const uint Parallelism = 1;

    [Fact]
    public void Argon2_Deterministic()
    {
        var service = new Argon2KeyDerivation();
        var salt = RandomNumberGenerator.GetBytes(32);

        var first = service.DeriveKey("correct horse battery staple", salt, MemoryKiB, Iterations, Parallelism);
        var second = service.DeriveKey("correct horse battery staple", salt, MemoryKiB, Iterations, Parallelism);

        Assert.Equal(32, first.Length);
        Assert.Equal(32, second.Length);
        Assert.Equal(first, second);
    }

    [Fact]
    public void Argon2_DifferentSalt_DifferentKey()
    {
        var service = new Argon2KeyDerivation();
        var salt = RandomNumberGenerator.GetBytes(32);
        var otherSalt = RandomNumberGenerator.GetBytes(32);
        otherSalt[0] ^= 0xFF;

        var first = service.DeriveKey("correct horse battery staple", salt, MemoryKiB, Iterations, Parallelism);
        var second = service.DeriveKey("correct horse battery staple", otherSalt, MemoryKiB, Iterations, Parallelism);

        Assert.False(first.AsSpan().SequenceEqual(second));
    }

    [Fact]
    public void Argon2_DifferentPassword_DifferentKey()
    {
        var service = new Argon2KeyDerivation();
        var salt = RandomNumberGenerator.GetBytes(32);

        var first = service.DeriveKey("password-one", salt, MemoryKiB, Iterations, Parallelism);
        var second = service.DeriveKey("password-two", salt, MemoryKiB, Iterations, Parallelism);

        Assert.False(first.AsSpan().SequenceEqual(second));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    public void Argon2_ShortSalt_Throws(int saltLength)
    {
        var service = new Argon2KeyDerivation();

        Assert.Throws<ArgumentException>(() =>
            service.DeriveKey("password", new byte[saltLength], MemoryKiB, Iterations, Parallelism));
    }

    [Fact]
    public void Argon2_NullSalt_Throws()
    {
        var service = new Argon2KeyDerivation();

        Assert.Throws<ArgumentNullException>(() =>
            service.DeriveKey("password", null!, MemoryKiB, Iterations, Parallelism));
    }

    [Fact]
    public void Argon2_ZeroMemory_Throws()
    {
        var service = new Argon2KeyDerivation();
        var salt = RandomNumberGenerator.GetBytes(32);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            service.DeriveKey("password", salt, 0, Iterations, Parallelism));
    }

    [Fact]
    public void Argon2_ZeroIterations_Throws()
    {
        var service = new Argon2KeyDerivation();
        var salt = RandomNumberGenerator.GetBytes(32);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            service.DeriveKey("password", salt, MemoryKiB, 0, Parallelism));
    }

    [Fact]
    public void Argon2_ZeroParallelism_Throws()
    {
        var service = new Argon2KeyDerivation();
        var salt = RandomNumberGenerator.GetBytes(32);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            service.DeriveKey("password", salt, MemoryKiB, Iterations, 0));
    }
}
