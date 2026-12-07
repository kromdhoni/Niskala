using System.Security.Cryptography;
using Niskala.Domain.Entities;
using Niskala.Security.KeyManagement;

namespace Niskala.UnitTests;

internal static class TestVaultHeaders
{
    public static VaultHeader Create(uint kdfMemoryKiB = 4096, uint kdfIterations = 1, uint kdfParallelism = 1)
    {
        var draft = new VaultHeader(
            Guid.NewGuid(),
            HeaderVersion: 1,
            KdfId: 1,
            KdfMemoryKiB: kdfMemoryKiB,
            KdfIterations: kdfIterations,
            KdfParallelism: kdfParallelism,
            RandomNumberGenerator.GetBytes(32),
            RandomNumberGenerator.GetBytes(32),
            RandomNumberGenerator.GetBytes(60),
            RandomNumberGenerator.GetBytes(60),
            new byte[32]);

        // Serialize computes the checksum; Deserialize validates the full header.
        return VaultHeaderCodec.Deserialize(VaultHeaderCodec.Serialize(draft));
    }
}
