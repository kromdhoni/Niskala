using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Niskala.Application.Services;
using Niskala.Domain.Contracts;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;
using Niskala.Storage;
using Xunit;

namespace Niskala.SecurityTests;

public sealed class TwoProcessTests : IDisposable
{
    private const string Password = "correct horse battery";
    private const int TimeoutSeconds = 90;

    private readonly string _root;

    public TwoProcessTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "niskala-2proc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void TwoProcess_SecondUnlock_Rejected()
    {
        var headerPath = CreateVault();

        // Parent holds the vault open.
        using var parent = BuildService();
        var unlocked = parent.Unlock(headerPath, Password);
        Assert.True(unlocked.Success, unlocked.ErrorCode);

        // A second process must not be able to open the same vault.
        var (exitCode, output) = RunTools("unlock", "--header", headerPath, "--password", Password);
        Assert.True(exitCode != 0, "Second process unlocked an exclusively-held vault: " + output);
    }

    [Fact]
    public void Recovery_InChildProcess_Succeeds()
    {
        var headerPath = CreateVault(out var recoveryKey);

        // No parent holds the vault: recovery from a separate process must succeed.
        var (exitCode, output) = RunTools("recover", "--header", headerPath, "--key", recoveryKey);
        Assert.True(exitCode == 0, "Recovery in a child process failed: " + output);
    }

    private VaultService BuildService()
        => new(
            new FileVaultHeaderStore(),
            new VaultKeyManager(new Argon2KeyDerivation(), new AesGcmCryptoService()),
            new AuditLog(Path.Combine(_root, "audit.log")),
            new SystemClock(),
            _root);

    private string CreateVault() => CreateVault(out _);

    private string CreateVault(out string recoveryKey)
    {
        using var service = BuildService();
        var pending = service.CreatePending(Password);
        recoveryKey = pending.RecoveryKeyBase32;
        service.CommitCreate(pending, TypedGroups(recoveryKey), acknowledged: true);
        return SingleHeader();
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

    private (int exitCode, string output) RunTools(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = @"C:\Program Files\dotnet\dotnet.exe",
            WorkingDirectory = RepoRoot(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("--project");
        startInfo.ArgumentList.Add(@"tools\Niskala.Tools");
        startInfo.ArgumentList.Add("--no-build");
        startInfo.ArgumentList.Add("--");
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        process.Start();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(TimeoutSeconds));
        process.WaitForExit(TimeoutSeconds * 1000);
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Niskala.Tools did not finish in time.");
        }

        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        return (process.ExitCode, output);
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && directory.Name != "NISKALA" && !File.Exists(Path.Combine(directory.FullName, "Niskala.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? AppContext.BaseDirectory;
    }
}
