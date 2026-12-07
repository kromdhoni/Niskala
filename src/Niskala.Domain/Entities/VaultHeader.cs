namespace Niskala.Domain.Entities;

/// <summary>
/// Immutable metadata describing a vault and the wrapped vault master key.
/// </summary>
public sealed record VaultHeader(
    Guid VaultId,
    uint HeaderVersion,
    uint KdfId,
    uint KdfMemoryKiB,
    uint KdfIterations,
    uint KdfParallelism,
    byte[] PasswordSalt,
    byte[] RecoverySalt,
    byte[] WrappedVmkPassword,
    byte[] WrappedVmkRecovery,
    byte[] HeaderSha256);
