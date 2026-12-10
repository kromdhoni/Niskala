using System.Security.Cryptography;
using System.Text;
using Niskala.Domain.Contracts;
using Niskala.Domain.Entities;
using Niskala.Security.MemoryProtection;

namespace Niskala.Security.KeyManagement;

/// <summary>
/// KDF parameters recorded in a vault header.
/// </summary>
public sealed record VaultCreationOptions(
    uint KdfMemoryKiB = 65536,
    uint KdfIterations = 3,
    uint KdfParallelism = 2);

/// <summary>
/// Result of creating a vault: the header, the one-time recovery key text, and the VMK.
/// </summary>
public sealed record VaultCreationResult(
    VaultHeader Header,
    string RecoveryKeyBase32,
    ISecureBuffer Vmk);

/// <summary>
/// Creates vault key material, unwraps the VMK with either credential, and wraps per-object DEKs.
/// </summary>
public sealed class VaultKeyManager
{
    private const int KeySize = 32;
    private const int TagSize = 16;
    private const int NonceSize = 12;
    private const string PasswordPurpose = "vmk:password";
    private const string RecoveryPurpose = "vmk:recovery";
    private const string DekPurpose = "dek";

    private readonly IKeyDerivation _kdf;
    private readonly ICryptoService _crypto;

    public VaultKeyManager(IKeyDerivation kdf, ICryptoService crypto)
    {
        ArgumentNullException.ThrowIfNull(kdf);
        ArgumentNullException.ThrowIfNull(crypto);

        _kdf = kdf;
        _crypto = crypto;
    }

    /// <summary>
    /// Derives a KEK from password using the KDF.
    /// </summary>
    public byte[] DeriveKey(string password, byte[] salt, uint memoryKiB, uint iterations, uint parallelism)
    {
        return _kdf.DeriveKey(password, salt, memoryKiB, iterations, parallelism);
    }

    /// <summary>
    /// Generates a VMK and recovery key, wraps the VMK under both credentials, and returns the validated header.
    /// </summary>
    public VaultCreationResult Create(string password, VaultCreationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(password);

        var settings = options ?? new VaultCreationOptions();
        var vaultId = Guid.NewGuid();
        var passwordSalt = RandomNumberGenerator.GetBytes(KeySize);
        var recoverySalt = RandomNumberGenerator.GetBytes(KeySize);
        var vmk = RandomNumberGenerator.GetBytes(KeySize);
        var recoveryKey = RecoveryKeyCodec.Generate();

        byte[]? passwordKek = null;
        byte[]? recoveryKek = null;

        try
        {
            passwordKek = _kdf.DeriveKey(
                password,
                passwordSalt,
                settings.KdfMemoryKiB,
                settings.KdfIterations,
                settings.KdfParallelism);

            var recoveryKeyBase32 = RecoveryKeyCodec.Encode(recoveryKey);
            recoveryKek = _kdf.DeriveKey(
                recoveryKeyBase32,
                recoverySalt,
                settings.KdfMemoryKiB,
                settings.KdfIterations,
                settings.KdfParallelism);

            var prefix = VaultHeaderCodec.HeaderPrefix(new VaultHeader(
                vaultId,
                VaultHeaderCodec.CurrentVersion,
                VaultHeaderCodec.CurrentKdfId,
                settings.KdfMemoryKiB,
                settings.KdfIterations,
                settings.KdfParallelism,
                passwordSalt,
                recoverySalt,
                Array.Empty<byte>(),
                Array.Empty<byte>(),
                Array.Empty<byte>()));

            var wrappedPassword = Wrap(passwordKek, vmk, prefix, PasswordPurpose);
            var wrappedRecovery = Wrap(recoveryKek, vmk, prefix, RecoveryPurpose);

            var draft = new VaultHeader(
                vaultId,
                VaultHeaderCodec.CurrentVersion,
                VaultHeaderCodec.CurrentKdfId,
                settings.KdfMemoryKiB,
                settings.KdfIterations,
                settings.KdfParallelism,
                passwordSalt,
                recoverySalt,
                wrappedPassword,
                wrappedRecovery,
                new byte[32]);

            var header = VaultHeaderCodec.Deserialize(VaultHeaderCodec.Serialize(draft));
            var secureVmk = SecureBuffer.From(vmk);

            return new VaultCreationResult(header, recoveryKeyBase32, secureVmk);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(vmk);
            CryptographicOperations.ZeroMemory(recoveryKey);

            if (passwordKek is not null)
            {
                CryptographicOperations.ZeroMemory(passwordKek);
            }

            if (recoveryKek is not null)
            {
                CryptographicOperations.ZeroMemory(recoveryKek);
            }
        }
    }

    /// <summary>
    /// Derives the password KEK from the header and unwraps the VMK.
    /// </summary>
    /// <exception cref="FormatException">The header is invalid.</exception>
    /// <exception cref="CryptographicException">The password is wrong or the wrap was tampered with.</exception>
    public ISecureBuffer UnlockWithPassword(VaultHeader header, string password)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(password);

        VaultHeaderCodec.Validate(header);
        var prefix = VaultHeaderCodec.HeaderPrefix(header);

        byte[]? kek = null;
        byte[]? vmk = null;

        try
        {
            kek = _kdf.DeriveKey(
                password,
                header.PasswordSalt,
                header.KdfMemoryKiB,
                header.KdfIterations,
                header.KdfParallelism);
            
            Console.WriteLine($"[DEBUG] VaultKeyManager.UnlockWithPassword: Password='{password}', Salt={Convert.ToHexString(header.PasswordSalt)}, MemKiB={header.KdfMemoryKiB}, Iter={header.KdfIterations}, Par={header.KdfParallelism}, KEK={Convert.ToHexString(kek)}");
            
            vmk = Unwrap(kek, header.WrappedVmkPassword, prefix, PasswordPurpose);
            Console.WriteLine($"[DEBUG] VaultKeyManager.UnlockWithPassword: Unwrap succeeded, VMK={Convert.ToHexString(vmk)}");
            if (vmk.Length != KeySize)
            {
                throw new CryptographicException("Vault key unwrap failed.");
            }

            return SecureBuffer.From(vmk);
        }
        finally
        {
            if (vmk is not null)
            {
                CryptographicOperations.ZeroMemory(vmk);
            }

            if (kek is not null)
            {
                CryptographicOperations.ZeroMemory(kek);
            }
        }
    }

    /// <summary>
    /// Parses the recovery key, derives its KEK from the header, and unwraps the VMK.
    /// </summary>
    /// <exception cref="FormatException">The header or recovery key text is invalid.</exception>
    /// <exception cref="CryptographicException">The recovery key is wrong or the wrap was tampered with.</exception>
    public ISecureBuffer UnlockWithRecoveryKey(VaultHeader header, string recoveryKeyBase32)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(recoveryKeyBase32);

        VaultHeaderCodec.Validate(header);

        var recoveryKey = RecoveryKeyCodec.Parse(recoveryKeyBase32);
        var recoveryKeyText = RecoveryKeyCodec.Encode(recoveryKey);
        var prefix = VaultHeaderCodec.HeaderPrefix(header);

        byte[]? kek = null;
        byte[]? vmk = null;

        try
        {
            kek = _kdf.DeriveKey(
                recoveryKeyText,
                header.RecoverySalt,
                header.KdfMemoryKiB,
                header.KdfIterations,
                header.KdfParallelism);

            vmk = Unwrap(kek, header.WrappedVmkRecovery, prefix, RecoveryPurpose);
            if (vmk.Length != KeySize)
            {
                throw new CryptographicException("Vault key unwrap failed.");
            }

            return SecureBuffer.From(vmk);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(recoveryKey);

            if (vmk is not null)
            {
                CryptographicOperations.ZeroMemory(vmk);
            }

            if (kek is not null)
            {
                CryptographicOperations.ZeroMemory(kek);
            }
        }
    }

    /// <summary>
    /// Wraps the 32-byte VMK under a KEK with AAD <c>prefix || purpose</c>.
    /// Produces the 60-byte wrap layout: nonce(12) || ciphertext(32) || tag(16).
    /// </summary>
    public byte[] WrapVmk(byte[] kek, ReadOnlySpan<byte> vmk, byte[] prefix, string purpose)
    {
        ArgumentNullException.ThrowIfNull(kek);
        ArgumentNullException.ThrowIfNull(prefix);

        if (vmk.Length != KeySize)
        {
            throw new ArgumentException($"VMK must be {KeySize} bytes.", nameof(vmk));
        }

        var aad = BuildAad(prefix, purpose);
        var payload = _crypto.Encrypt(kek, vmk, aad, out var nonce);

        if (payload.Length != KeySize + TagSize)
        {
            throw new CryptographicException("Unexpected wrapped key size.");
        }

        var wrap = new byte[VaultHeaderCodec.WrapSize];
        nonce.AsSpan().CopyTo(wrap);
        payload.AsSpan().CopyTo(wrap.AsSpan(NonceSize));
        return wrap;
    }

    /// <summary>
    /// Wraps a 32-byte DEK under the VMK with AAD <c>objectId || "dek"</c>.
    /// </summary>
    public byte[] WrapDek(ISecureBuffer vmk, Guid objectId, ReadOnlySpan<byte> dek, out byte[] nonce)
    {
        ArgumentNullException.ThrowIfNull(vmk);

        if (dek.Length != KeySize)
        {
            throw new ArgumentException($"DEK must be {KeySize} bytes.", nameof(dek));
        }

        var aad = BuildDekAad(objectId);
        return _crypto.Encrypt(vmk.Span, dek, aad, out nonce);
    }

    /// <summary>
    /// Unwraps a DEK wrapped by <see cref="WrapDek"/>.
    /// </summary>
    /// <exception cref="CryptographicException">Authentication failed or the DEK length is wrong.</exception>
    public byte[] UnwrapDek(ISecureBuffer vmk, Guid objectId, byte[] nonce, ReadOnlySpan<byte> wrapped)
    {
        ArgumentNullException.ThrowIfNull(vmk);
        ArgumentNullException.ThrowIfNull(nonce);

        var aad = BuildDekAad(objectId);
        byte[] dek;

        try
        {
            dek = _crypto.Decrypt(vmk.Span, nonce, wrapped, aad);
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            throw new CryptographicException("DEK unwrap failed.");
        }

        if (dek.Length != KeySize)
        {
            CryptographicOperations.ZeroMemory(dek);
            throw new CryptographicException("DEK unwrap failed.");
        }

        return dek;
    }

    private byte[] Wrap(byte[] kek, ReadOnlySpan<byte> plaintext, byte[] prefix, string purpose)
    {
        var aad = BuildAad(prefix, purpose);
        var payload = _crypto.Encrypt(kek, plaintext, aad, out var nonce);

        if (payload.Length != KeySize + TagSize)
        {
            throw new CryptographicException("Unexpected wrapped key size.");
        }

        // Wrap layout: nonce(12) || ciphertext(32) || tag(16) = 60 bytes.
        var wrap = new byte[VaultHeaderCodec.WrapSize];
        nonce.AsSpan().CopyTo(wrap);
        payload.AsSpan().CopyTo(wrap.AsSpan(NonceSize));
        return wrap;
    }

    private byte[] Unwrap(byte[] kek, byte[] wrap, byte[] prefix, string purpose)
    {
        var aad = BuildAad(prefix, purpose);

        try
        {
            return _crypto.Decrypt(
                kek,
                wrap.AsSpan(0, NonceSize),
                wrap.AsSpan(NonceSize),
                aad);
        }
        catch (CryptographicException)
        {
            throw new CryptographicException("Vault key unwrap failed.");
        }
    }

    private static byte[] BuildAad(byte[] prefix, string purpose)
    {
        var purposeBytes = Encoding.UTF8.GetBytes(purpose);
        var aad = new byte[prefix.Length + purposeBytes.Length];
        prefix.AsSpan().CopyTo(aad);
        purposeBytes.CopyTo(aad, prefix.Length);
        return aad;
    }

    private static byte[] BuildDekAad(Guid objectId)
    {
        var purposeBytes = Encoding.UTF8.GetBytes(DekPurpose);
        var aad = new byte[16 + purposeBytes.Length];
        objectId.ToByteArray().AsSpan().CopyTo(aad);
        purposeBytes.CopyTo(aad, 16);
        return aad;
    }
}
