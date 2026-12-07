using System.Security.Cryptography;
using Konscious.Security.Cryptography;
using Niskala.Security.Encryption;
using Niskala.Security.KeyManagement;
using Xunit;

namespace Niskala.SecurityTests;

/// <summary>
/// Known-answer tests against published standards, so "encrypt/decrypt works" is
/// backed by external vectors, not just a round-trip with itself.
/// </summary>
public sealed class KnownAnswerTests
{
    [Fact]
    public void AesGcm_NistKat_Case16_Matches()
    {
        // NIST GCM Test Case 16 (AES-256, 96-bit IV, 160-bit AAD).
        var key = Hex("feffe9928665731c6d6a8f9467308308feffe9928665731c6d6a8f9467308308");
        var plaintext = Hex(
            "d9313225f88406e5a55909c5aff5269a86a7a9531534f7da2e4c303d8a318a72" +
            "1c3c0c95956809532fcf0e2449a6b525b16aedf5aa0de657ba637b39");
        var aad = Hex("feedfacedeadbeeffeedfacedeadbeefabaddad2");
        var iv = Hex("cafebabefacedbaddecaf888");
        var expectedCiphertext = Hex(
            "522dc1f099567d07f47f37a32a84427d643a8cdcbfe5c0c97598a2bd2555d1aa" +
            "8cb08e48590dbb3da7b08b1056828838c5f61e6393ba7a0abcc9f662");
        var expectedTag = Hex("76fc6ece0f4e1768cddf8853bb2d551b");

        var service = new AesGcmCryptoService();
        var decrypted = service.Decrypt(key, iv, [.. expectedCiphertext, .. expectedTag], aad);

        Assert.Equal(plaintext, decrypted);
    }

    [Fact]
    public void Argon2id_Rfc9106_Kat_Matches()
    {
        // RFC 9106 §5.1 Argon2id test vector with secret and associated data.
        var password = Repeat(0x01, 32);
        var salt = Repeat(0x02, 16);
        var secret = Repeat(0x03, 8);
        var associatedData = Repeat(0x04, 12);
        var expectedTag = Hex("0d640df58d78766c08c037a34a8b53c9d01ef0452d75b65eb52520e96b01e659");

        using var argon = new Argon2id(password)
        {
            Salt = salt,
            MemorySize = 32,
            Iterations = 3,
            DegreeOfParallelism = 4,
            KnownSecret = secret,
            AssociatedData = associatedData,
        };

        var tag = argon.GetBytes(32);

        Assert.Equal(expectedTag, tag);
    }

    [Fact]
    public void VaultHeader_NonStandardParams_AreRejected()
    {
        // Parameter bounds are security-relevant (pre-auth DoS via a tampered
        // header): memory above 1 GiB must be rejected, never clamped.
        var header = new Niskala.Domain.Entities.VaultHeader(
            Guid.NewGuid(),
            HeaderVersion: 1,
            KdfId: 1,
            KdfMemoryKiB: 2 * 1024 * 1024,
            KdfIterations: 3,
            KdfParallelism: 2,
            PasswordSalt: new byte[32],
            RecoverySalt: new byte[32],
            WrappedVmkPassword: new byte[60],
            WrappedVmkRecovery: new byte[60],
            HeaderSha256: new byte[32]);

        Assert.Throws<FormatException>(() =>
            VaultHeaderCodec.Deserialize(VaultHeaderCodec.Serialize(header)));
    }

    private static byte[] Hex(string hex) => Convert.FromHexString(hex.Replace(" ", string.Empty));

    private static byte[] Repeat(byte value, int count)
    {
        var data = new byte[count];
        Array.Fill(data, value);
        return data;
    }
}
