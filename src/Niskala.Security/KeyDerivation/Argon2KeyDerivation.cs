using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;
using Niskala.Domain.Contracts;

namespace Niskala.Security.KeyDerivation;

/// <summary>
/// Argon2id key derivation returning a 32-byte key.
/// </summary>
public sealed class Argon2KeyDerivation : IKeyDerivation
{
    private const int DerivedKeySizeInBytes = 32;
    private const int MinimumSaltSizeInBytes = 16;

    public byte[] DeriveKey(string password, byte[] salt, uint memoryKiB, uint iterations, uint parallelism)
    {
        ArgumentNullException.ThrowIfNull(password);
        ArgumentNullException.ThrowIfNull(salt);

        if (salt.Length < MinimumSaltSizeInBytes)
        {
            throw new ArgumentException($"Salt must be at least {MinimumSaltSizeInBytes} bytes.", nameof(salt));
        }

        ValidatePositive(memoryKiB, nameof(memoryKiB));
        ValidatePositive(iterations, nameof(iterations));
        ValidatePositive(parallelism, nameof(parallelism));

        var passwordBytes = Encoding.UTF8.GetBytes(password);
        try
        {
            using var argon2 = new Argon2id(passwordBytes)
            {
                Salt = salt,
                MemorySize = (int)memoryKiB,
                Iterations = (int)iterations,
                DegreeOfParallelism = (int)parallelism,
            };

            return argon2.GetBytes(DerivedKeySizeInBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

    private static void ValidatePositive(uint value, string paramName)
    {
        if (value == 0 || value > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Value must be a positive 32-bit integer.");
        }
    }
}
