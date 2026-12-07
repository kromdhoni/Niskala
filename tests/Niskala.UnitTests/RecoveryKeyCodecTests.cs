using System.Security.Cryptography;
using System.Text;
using Niskala.Security.KeyManagement;

namespace Niskala.UnitTests;

public sealed class RecoveryKeyCodecTests
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    [Fact]
    public void Encode_Len52_Base32()
    {
        var key = RandomNumberGenerator.GetBytes(32);

        var encoded = RecoveryKeyCodec.Encode(key);

        Assert.Equal(52, encoded.Length);
        Assert.All(encoded, c => Assert.Contains(c, Alphabet));
    }

    [Fact]
    public void Encode_AllZeroKey_Is52As()
    {
        Assert.Equal(new string('A', 52), RecoveryKeyCodec.Encode(new byte[32]));
    }

    [Fact]
    public void Encode_KnownVector_MatchesRfc4648()
    {
        // RFC 4648 section 10 sample, unpadded: "foobar" -> "MZXW6YTBOI".
        Assert.Equal("MZXW6YTBOI", RecoveryKeyCodec.Encode("foobar"u8));
    }

    [Fact]
    public void Generate_Returns32RandomBytes()
    {
        var first = RecoveryKeyCodec.Generate();
        var second = RecoveryKeyCodec.Generate();

        Assert.Equal(32, first.Length);
        Assert.Equal(32, second.Length);
        Assert.False(first.AsSpan().SequenceEqual(second));
    }

    [Fact]
    public void Parse_Roundtrip()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var encoded = RecoveryKeyCodec.Encode(key);

        var decoded = RecoveryKeyCodec.Parse(encoded);

        Assert.Equal(key, decoded);
    }

    [Fact]
    public void Parse_NormalizesCaseWhitespaceAndHyphens()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var encoded = RecoveryKeyCodec.Encode(key);

        var decoded = RecoveryKeyCodec.Parse(WithSeparators(encoded.ToLowerInvariant()));

        Assert.Equal(key, decoded);
    }

    [Fact]
    public void Parse_InvalidChars_Throws()
    {
        Assert.Throws<FormatException>(() => RecoveryKeyCodec.Parse("0189!@#$%^&*()"));
    }

    [Fact]
    public void Parse_WrongDecodedLength_Throws()
    {
        var tooShort = RecoveryKeyCodec.Encode(RandomNumberGenerator.GetBytes(16));

        Assert.Throws<FormatException>(() => RecoveryKeyCodec.Parse(tooShort));
    }

    [Fact]
    public void Parse_Empty_Throws()
    {
        Assert.Throws<FormatException>(() => RecoveryKeyCodec.Parse(string.Empty));
    }

    private static string WithSeparators(string encoded)
    {
        var builder = new StringBuilder(encoded.Length + 16);
        for (var i = 0; i < encoded.Length; i++)
        {
            if (i > 0 && i % 8 == 0)
            {
                builder.Append(" - ");
            }

            builder.Append(encoded[i]);
        }

        return builder.ToString();
    }
}
