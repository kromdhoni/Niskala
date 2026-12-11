using System.IO;
using System.Text.RegularExpressions;
using Niskala.Application.Services;
using Niskala.Desktop.Logging;
using Niskala.Domain.Contracts;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;
using Niskala.Storage;
using Serilog;
using Xunit;

namespace Niskala.SecurityTests;

public sealed class SecretsLeakTests : IDisposable
{
    private const string PasswordCanary = "ZEBRA-CANARY-pw-7Q2x";
    private const string LogDirectory = "niskala-secretsleak-logs";

    private readonly string _root;

    public SecretsLeakTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "niskala-secretsleak-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        Log.CloseAndFlush();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void SecretsLeak_LogsAndAudit_NoPasswordOrKey()
    {
        var auditPath = Path.Combine(_root, "audit.log");
        var logPath = Path.Combine(_root, "app.log");

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.File(logPath)
            .CreateLogger();

        var recoveryKey = RunFullFlow(auditPath);

        Log.CloseAndFlush();

        var auditText = File.ReadAllText(auditPath);
        var logText = File.ReadAllText(logPath);
        var all = auditText + Environment.NewLine + logText;

        Assert.DoesNotContain(PasswordCanary, all, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Normalize(recoveryKey), Normalize(all), StringComparison.OrdinalIgnoreCase);

        // Half the key must not leak either (a truncated leak is still a leak).
        Assert.DoesNotContain(Normalize(recoveryKey)[..26], Normalize(all), StringComparison.OrdinalIgnoreCase);

        // The audit log must contain the expected lifecycle events.
        Assert.Contains("vault.created", auditText);
        Assert.Contains("auth.failure", auditText);
        Assert.Contains("auth.success", auditText);
        Assert.Contains("recovery.success", auditText);
        Assert.Contains("vault.locked", auditText);
    }

    [Fact]
    public void SafeLog_ImportFailure_DoesNotWriteFilePathOrName()
    {
        var logPath = Path.Combine(_root, "safelog.log");
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.File(logPath)
            .CreateLogger();

        var canaryPath = "C:\\Users\\kromd\\Pictures\\secret-photo-canary.jpg";
        var error = new FileNotFoundException(
            $"Could not find file '{canaryPath}'.",
            "secret-photo-canary.jpg");

        SafeLog.LogImportFailure(error);
        SafeLog.LogFailure("Unhandled UI exception.", error);

        Log.CloseAndFlush();
        var logText = File.ReadAllText(logPath);

        Assert.DoesNotContain("secret-photo-canary", logText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Pictures", logText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(canaryPath, logText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("FileNotFoundException", logText);
    }

    [Fact]
    public void SecurityAssembly_ContainsNoCredentialDebugOutput()
    {
        // Regression gate (round-8 material fix #1): VaultKeyManager once
        // printed password/KEK/VMK via Console.WriteLine without a DEBUG
        // guard, shipping the strings in the Release DLL inside the MSI.
        var path = typeof(Niskala.Security.KeyManagement.VaultKeyManager).Assembly.Location;
        var bytes = File.ReadAllBytes(path);
        var utf8 = System.Text.Encoding.UTF8.GetString(bytes);
        var utf16 = System.Text.Encoding.Unicode.GetString(bytes);

        Assert.DoesNotContain("[DEBUG] VaultKeyManager", utf8);
        Assert.DoesNotContain("[DEBUG] VaultKeyManager", utf16);
        Assert.DoesNotContain("UnlockWithPassword: Password=", utf16);
        Assert.DoesNotContain("Unwrap succeeded, VMK=", utf16);
    }

    private static string Normalize(string text)
        => Regex.Replace(text.ToUpperInvariant(), "[^A-Z0-9]", string.Empty);

    private string RunFullFlow(string auditPath)
    {
        using var service = new VaultService(
            new FileVaultHeaderStore(),
            new VaultKeyManager(new Argon2KeyDerivation(), new AesGcmCryptoService()),
            new AuditLog(auditPath),
            new SystemClock(),
            _root);

        var pending = service.CreatePending(PasswordCanary);
        var recoveryKey = pending.RecoveryKeyBase32;
        service.CommitCreate(
            pending,
            TypedGroups(recoveryKey),
            acknowledged: true);
        var headerPath = SingleHeader();
        service.Lock();

        // Wrong attempt (auth.failure), correct attempt (auth.success), lock,
        // recovery (recovery.success) — the lifecycle an attacker would observe.
        var wrong = service.Unlock(headerPath, "totally-wrong-password-42");
        Assert.False(wrong.Success);

        // The progressive delay after one failure is 1 s (real clock here).
        Thread.Sleep(1100);

        var right = service.Unlock(headerPath, PasswordCanary);
        Assert.True(right.Success, right.ErrorCode);
        service.Lock();

        var recovered = service.Recover(headerPath, recoveryKey);
        Assert.True(recovered.Success, recovered.ErrorCode);
        service.Lock();

        return recoveryKey;
    }

    private string SingleHeader()
    {
        var headers = Directory.GetFiles(Path.Combine(_root, "vaults"), "vault.header", SearchOption.AllDirectories);
        Assert.Single(headers);
        return headers[0];
    }

    private static string TypedGroups(string key)
    {
        var groups = key.Replace(" ", string.Empty);
        return string.Concat(
            groups.AsSpan(0, 6),
            groups.AsSpan(18, 6),
            groups.AsSpan(42, 6));
    }
}
