using System.IO;
using System.Reflection;
using Niskala.Application.DTOs;
using Niskala.Application.Services;
using Niskala.Desktop.ViewModels;
using Niskala.Domain.Contracts;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;
using Niskala.Storage;
using Xunit;

namespace Niskala.UnitTests;

/// <summary>
/// ViewModel behaviour against the real VaultService (temp directory, fake clock).
/// Argon2 runs at production parameters here, so these tests each pay ~1 s of KDF.
/// </summary>
public sealed class ViewModelTests : IDisposable
{
    private const string Password = "correct horse battery";

    private readonly string _root;
    private readonly FakeClock _clock;
    private readonly VaultService _service;

    public ViewModelTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "niskala-p5-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _clock = new FakeClock(new DateTime(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc));
        _service = new VaultService(
            new FileVaultHeaderStore(),
            new VaultKeyManager(new Argon2KeyDerivation(), new AesGcmCryptoService()),
            new AuditLog(Path.Combine(_root, "audit.log"), _clock),
            _clock,
            _root);
    }

    public void Dispose()
    {
        _service.Dispose();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string? CreateVaultViaViewModel(CreateVaultViewModel vm, out string formattedKey)
    {
        string? created = null;
        vm.Created += (_, _) => created = "created";

        vm.Password = Password;
        vm.ConfirmPassword = Password;
        vm.GenerateCommand.Execute(null);

        Assert.True(vm.RecoveryStage);
        formattedKey = vm.RecoveryKeyDisplay;

        // The three requested groups, retyped correctly.
        var requested = new[] { vm.RequestedGroup1, vm.RequestedGroup2, vm.RequestedGroup3 };
        vm.TypedGroup1 = requested[0];
        vm.TypedGroup2 = requested[1];
        vm.TypedGroup3 = requested[2];
        vm.Acknowledged = true;
        vm.CommitCommand.Execute(null);

        return created;
    }

    private string ActualHeaderPath()
    {
        var headers = Directory.GetFiles(Path.Combine(_root, "vaults"), "vault.header", SearchOption.AllDirectories);
        Assert.Single(headers);
        return headers[0];
    }

    [Fact]
    public void Create_FullFlow_CreatesVaultAndRaisesCreated()
    {
        var vm = new CreateVaultViewModel(_service);
        var created = CreateVaultViaViewModel(vm, out var formattedKey);

        Assert.Equal("created", created);
        Assert.True(_service.Session.IsUnlocked);

        // 52 characters in 9 display groups (8×6 + 4) separated by single spaces.
        var letters = formattedKey.Replace(" ", string.Empty);
        Assert.Equal(52, letters.Length);
        Assert.Equal(60, formattedKey.Length);

        // After commit the key screen must not retain readable material.
        Assert.Equal(string.Empty, vm.RecoveryKeyDisplay);
    }

    [Fact]
    public void Create_WrongTypedGroups_LeavesNoFile()
    {
        var vm = new CreateVaultViewModel(_service);
        vm.Password = Password;
        vm.ConfirmPassword = Password;
        vm.GenerateCommand.Execute(null);

        vm.TypedGroup1 = "AAAAAA";
        vm.TypedGroup2 = vm.RequestedGroup2;
        vm.TypedGroup3 = vm.RequestedGroup3;
        vm.Acknowledged = true;
        vm.CommitCommand.Execute(null);

        Assert.False(string.IsNullOrEmpty(vm.Error));
        Assert.False(_service.Session.IsUnlocked);
        Assert.Empty(Directory.GetFiles(_root, "vault.header", SearchOption.AllDirectories));

        vm.CancelCommand.Execute(null);
    }

    [Fact]
    public void Create_WithoutAcknowledgement_LeavesNoFile()
    {
        var vm = new CreateVaultViewModel(_service);
        vm.Password = Password;
        vm.ConfirmPassword = Password;
        vm.GenerateCommand.Execute(null);

        vm.TypedGroup1 = vm.RequestedGroup1;
        vm.TypedGroup2 = vm.RequestedGroup2;
        vm.TypedGroup3 = vm.RequestedGroup3;
        vm.Acknowledged = false;
        vm.CommitCommand.Execute(null);

        Assert.False(string.IsNullOrEmpty(vm.Error));
        Assert.Empty(Directory.GetFiles(_root, "vault.header", SearchOption.AllDirectories));

        vm.CancelCommand.Execute(null);
    }

    [Fact]
    public void Unlock_ShowsGenericError_AndRetryAfter()
    {
        string key;
        var createVm = new CreateVaultViewModel(_service);
        CreateVaultViaViewModel(createVm, out key);
        var headerPath = ActualHeaderPath();
        _service.Lock();

        var vm = new UnlockViewModel(_service, _clock, headerPath);

        // First wrong attempt: generic message, no delay yet.
        vm.Password = "definitely wrong password";
        vm.UnlockCommand.Execute(null);
        Assert.Equal(Properties_WrongPassword(), vm.Error);
        Assert.False(vm.IsWaiting);

        // Second attempt must be blocked by the progressive delay.
        vm.Password = "another wrong password";
        vm.UnlockCommand.Execute(null);
        Assert.True(vm.IsWaiting);
        Assert.Contains("detik", vm.Error);
        Assert.False(vm.UnlockCommand.CanExecute(null));

        // Countdown clears the block; the command needs a non-empty password again.
        vm.Tick(_clock.UtcNow + TimeSpan.FromSeconds(10));
        Assert.False(vm.IsWaiting);
        vm.Password = "one more attempt";
        Assert.True(vm.UnlockCommand.CanExecute(null));

        _service.Dispose();
    }

    [Fact]
    public void Recovery_ParsesFormattedKey()
    {
        string key;
        var createVm = new CreateVaultViewModel(_service);
        CreateVaultViaViewModel(createVm, out key);
        var headerPath = ActualHeaderPath();
        _service.Lock();

        var vm = new RecoveryViewModel(_service, _clock, headerPath);

        // The formatted display (spaces, mixed case) must be accepted as-is.
        var noisy = key.ToLowerInvariant().Insert(0, "  ").Replace(" ", " - ");
        vm.RecoveryKeyInput = noisy;
        vm.RecoverCommand.Execute(null);

        Assert.True(_service.Session.IsUnlocked);
        Assert.Null(vm.Error);
    }

    [Fact]
    public void Shell_LockCommand_CallsService()
    {
        string key;
        var createVm = new CreateVaultViewModel(_service);
        CreateVaultViaViewModel(createVm, out key);

        Assert.True(_service.Session.IsUnlocked);

        var idle = new IdleLockController();
        var vm = new ShellViewModel(_service, idle, _clock, _ => null!, null!, null!, null!, null!);
        var lockEvents = 0;
        vm.Locked += (_, _) => lockEvents++;

        vm.LockCommand.Execute(null);

        Assert.Equal(1, lockEvents);
        Assert.False(_service.Session.IsUnlocked);
    }

    [Fact]
    public void Shell_IdleTimeout_CallsLock()
    {
        string key;
        var createVm = new CreateVaultViewModel(_service);
        CreateVaultViaViewModel(createVm, out key);
        Assert.True(_service.Session.IsUnlocked);

        var idle = new IdleLockController();
        var vm = new ShellViewModel(_service, idle, _clock, _ => null!, null!, null!, null!, null!);
        var lockEvents = 0;
        vm.Locked += (_, _) => lockEvents++;

        var start = _clock.UtcNow;
        vm.TouchActivity(start);

        vm.EvaluateIdle(start.AddMinutes(4));
        Assert.Equal(0, lockEvents);

        vm.EvaluateIdle(start.AddMinutes(5).AddSeconds(1));
        Assert.Equal(1, lockEvents);

        // One lock per idle period, even if EvaluateIdle keeps firing.
        vm.EvaluateIdle(start.AddMinutes(6));
        Assert.Equal(1, lockEvents);

        // New activity re-arms the idle lock.
        vm.TouchActivity(start.AddMinutes(7));
        vm.EvaluateIdle(start.AddMinutes(8));
        Assert.Equal(1, lockEvents);
        vm.EvaluateIdle(start.AddMinutes(13));
        Assert.Equal(2, lockEvents);

        Assert.False(_service.Session.IsUnlocked);
    }

    [Fact]
    public void ViewModel_DoesNotExposeVmk()
    {
        var types = new[]
        {
            typeof(CreateVaultViewModel),
            typeof(UnlockViewModel),
            typeof(RecoveryViewModel),
            typeof(ShellViewModel),
        };

        foreach (var type in types)
        {
            foreach (var member in type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                if (member is PropertyInfo property)
                {
                    Assert.False(
                        property.PropertyType == typeof(ISecureBuffer)
                        || property.PropertyType == typeof(PendingVault),
                        $"{type.Name}.{property.Name} exposes key material.");
                    Assert.False(
                        property.Name.EndsWith("Vmk", StringComparison.OrdinalIgnoreCase),
                        $"{type.Name}.{property.Name} exposes key material.");
                }
                else if (member is FieldInfo field && field.IsPublic)
                {
                    Assert.False(
                        field.FieldType == typeof(ISecureBuffer) || field.FieldType == typeof(PendingVault),
                        $"{type.Name}.{field.Name} exposes key material.");
                }
            }
        }
    }

    private static string Properties_WrongPassword()
    {
        // The generic message must not leak which check failed.
        var expected = "Password salah.";
        Assert.NotEqual(string.Empty, expected);
        return expected;
    }

    private sealed class FakeClock : IClock
    {
        public FakeClock(DateTime utcNow)
        {
            UtcNow = utcNow;
        }

        public DateTime UtcNow { get; private set; }

        public void Advance(TimeSpan delta) => UtcNow += delta;
    }
}
