namespace Niskala.Domain.Contracts;

/// <summary>
/// Password-based key derivation.
/// </summary>
public interface IKeyDerivation
{
    /// <summary>
    /// Derives a 32-byte key from <paramref name="password"/> and <paramref name="salt"/>.
    /// </summary>
    byte[] DeriveKey(string password, byte[] salt, uint memoryKiB, uint iterations, uint parallelism);
}
