using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Niskala.Domain.Contracts;
using Niskala.Domain.Enums;

namespace Niskala.Storage;

/// <summary>
/// Append-only UTF-8 audit log with a SHA-256 hash chain per line:
/// <c>{timestampUtc}|{eventType}|{detail}|{prevHash}|{hash}</c>.
/// The hash covers the whole line before the final <c>|hash</c>.
/// </summary>
public sealed class AuditLog : IAuditLog
{
    private const int HashHexLength = 64;

    private static readonly string GenesisHash = new('0', HashHexLength);
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly object _gate = new();
    private readonly string _path;
    private readonly IClock _clock;

    private string? _lastHash;

    public AuditLog(string path)
        : this(path, new SystemClock())
    {
    }

    public AuditLog(string path, IClock clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(clock);

        _path = Path.GetFullPath(path);
        _clock = clock;
    }

    public void Append(AuditEventType type, string detail)
    {
        ArgumentNullException.ThrowIfNull(detail);

        lock (_gate)
        {
            var previousHash = _lastHash ?? ReadLastHash();
            var timestamp = FormatTimestamp(_clock.UtcNow);
            var eventName = WireName(type);
            var safeDetail = Sanitize(detail);
            var prefix = string.Join('|', timestamp, eventName, safeDetail, previousHash);
            var hash = ComputeHash(prefix);

            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var bytes = Utf8NoBom.GetBytes(prefix + "|" + hash + "\n");
            using (var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            _lastHash = hash;
        }
    }

    public bool VerifyChain()
    {
        lock (_gate)
        {
            string text;
            try
            {
                if (!File.Exists(_path))
                {
                    return true;
                }

                text = File.ReadAllText(_path, Utf8NoBom);
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }

            text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            if (text.EndsWith('\n'))
            {
                text = text[..^1];
            }

            if (text.Length == 0)
            {
                return true;
            }

            var previousHash = GenesisHash;

            foreach (var line in text.Split('\n'))
            {
                if (!TryVerifyLine(line, previousHash, out var hash))
                {
                    return false;
                }

                previousHash = hash;
            }

            return true;
        }
    }

    private string ReadLastHash()
    {
        if (!File.Exists(_path))
        {
            return GenesisHash;
        }

        string text;
        try
        {
            text = File.ReadAllText(_path, Utf8NoBom);
        }
        catch (IOException error)
        {
            throw new InvalidOperationException("The audit log cannot be read.", error);
        }

        text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (text.EndsWith('\n'))
        {
            text = text[..^1];
        }

        if (text.Length == 0)
        {
            return GenesisHash;
        }

        var lines = text.Split('\n');
        var lastLine = lines[^1];
        var parts = lastLine.Split('|');

        if (parts.Length != 5 || !IsHex64(parts[4]))
        {
            throw new InvalidOperationException("The audit log chain is corrupt; refusing to append.");
        }

        return parts[4];
    }

    private static bool TryVerifyLine(string line, string expectedPreviousHash, out string hash)
    {
        hash = string.Empty;

        var parts = line.Split('|');
        if (parts.Length != 5)
        {
            return false;
        }

        var timestamp = parts[0];
        var eventName = parts[1];
        var detail = parts[2];
        var previousHash = parts[3];
        var storedHash = parts[4];

        if (!IsHex64(previousHash) || !IsHex64(storedHash))
        {
            return false;
        }

        if (!string.Equals(previousHash, expectedPreviousHash, StringComparison.Ordinal))
        {
            return false;
        }

        if (!DateTime.TryParse(
                timestamp,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out _))
        {
            return false;
        }

        var prefix = string.Join('|', timestamp, eventName, detail, previousHash);
        if (!string.Equals(ComputeHash(prefix), storedHash, StringComparison.Ordinal))
        {
            return false;
        }

        hash = storedHash;
        return true;
    }

    private static string ComputeHash(string lineWithoutHash)
    {
        var digest = SHA256.HashData(Utf8NoBom.GetBytes(lineWithoutHash));
        return Convert.ToHexString(digest).ToLowerInvariant();
    }

    private static string FormatTimestamp(DateTime utcNow)
    {
        var utc = utcNow.Kind switch
        {
            DateTimeKind.Utc => utcNow,
            DateTimeKind.Local => utcNow.ToUniversalTime(),
            _ => DateTime.SpecifyKind(utcNow, DateTimeKind.Utc),
        };

        return utc.ToString("O", CultureInfo.InvariantCulture);
    }

    private static string Sanitize(string detail)
    {
        if (detail.Length == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(detail.Length);
        foreach (var character in detail)
        {
            builder.Append(
                character is '\r' or '\n' or '|' || char.IsControl(character)
                    ? ' '
                    : character);
        }

        return builder.ToString();
    }

    private static bool IsHex64(string value)
    {
        if (value.Length != HashHexLength)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!char.IsAsciiHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    private static string WireName(AuditEventType type)
    {
        return type switch
        {
            AuditEventType.VaultCreated => "vault.created",
            AuditEventType.AuthSuccess => "auth.success",
            AuditEventType.AuthFailure => "auth.failure",
            AuditEventType.VaultLocked => "vault.locked",
            AuditEventType.RecoveryUsed => "recovery.success",
            AuditEventType.VaultUnlocked => "vault.unlocked",
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown audit event type."),
        };
    }
}
