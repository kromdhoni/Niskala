using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Application.Services;
using Niskala.Application.DTOs;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// Drives the two-stage vault creation flow: password choice first, then the
/// one-time recovery-key acknowledgement screen. The vault header is only
/// written by <see cref="VaultService.CommitCreate"/> after the user types back
/// three requested groups and ticks the acknowledgement.
/// </summary>
public partial class CreateVaultViewModel : ObservableObject
{
    public const int MinimumPasswordLength = 12;

    private readonly VaultService _service;
    private PendingVault? _pending;

    public event EventHandler? Created;

    public event EventHandler? Cancelled;

    public CreateVaultViewModel(VaultService service)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
    }

    public static string Title => Properties.Strings.CreateVaultTitle;

    public static string Instruction => Properties.Strings.CreateVaultInstruction;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GenerateCommand))]
    private string _password = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GenerateCommand))]
    private string _confirmPassword = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CommitCommand))]
    private string _typedGroup1 = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CommitCommand))]
    private string _typedGroup2 = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CommitCommand))]
    private string _typedGroup3 = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CommitCommand))]
    private bool _acknowledged;

    [ObservableProperty]
    private bool _recoveryStage;

    [ObservableProperty]
    private string _recoveryKeyDisplay = string.Empty;

    [ObservableProperty]
    private string _requestedGroup1 = string.Empty;

    [ObservableProperty]
    private string _requestedGroup2 = string.Empty;

    [ObservableProperty]
    private string _requestedGroup3 = string.Empty;

    [ObservableProperty]
    private string? _error;

    public bool IsPasswordStage => !RecoveryStage;

    public bool PasswordsMatch => Password.Length >= MinimumPasswordLength && Password == ConfirmPassword;

    private bool CanGenerate() => PasswordsMatch;

    private bool CanCommit() =>
        Acknowledged
        && TypedGroup1.Trim().Length >= RecoveryGroups.GroupSize
        && TypedGroup2.Trim().Length >= RecoveryGroups.GroupSize
        && TypedGroup3.Trim().Length >= RecoveryGroups.GroupSize;

    [RelayCommand(CanExecute = nameof(CanGenerate))]
    private void Generate()
    {
        Error = null;

        PendingVault pending;
        try
        {
            pending = _service.CreatePending(Password);
        }
        catch (ArgumentException)
        {
            Error = Properties.Strings.PasswordTooShort;
            ClearPasswordFields();
            return;
        }

        _pending = pending;
        RecoveryKeyDisplay = RecoveryGroups.Format(pending.RecoveryKeyBase32);

        var requested = RecoveryGroups.ExtractRequested(pending.RecoveryKeyBase32);
        RequestedGroup1 = requested[0];
        RequestedGroup2 = requested[1];
        RequestedGroup3 = requested[2];

        TypedGroup1 = TypedGroup2 = TypedGroup3 = string.Empty;
        Acknowledged = false;
        RecoveryStage = true;
        OnPropertyChanged(nameof(IsPasswordStage));

        ClearPasswordFields();
    }

    [RelayCommand(CanExecute = nameof(CanCommit))]
    private void Commit()
    {
        if (_pending is null)
        {
            return;
        }

        Error = null;

        var typed = RecoveryGroups.Concatenate(new[] { TypedGroup1, TypedGroup2, TypedGroup3 });

        try
        {
            _service.CommitCreate(_pending, typed, Acknowledged);
        }
        catch (InvalidOperationException error)
        {
            Error = error.Message.Contains("does not match")
                ? "Grup recovery key yang diketik tidak cocok. Periksa tulisan Anda, lalu coba lagi."
                : error.Message.Contains("acknowledgement")
                    ? "Centang persetujuan menyimpan recovery key terlebih dahulu."
                    : error.Message.Contains("another process")
                        ? "Vault sedang dibuka proses lain. Tutup aplikasi NISKALA lain, lalu coba lagi."
                        : "Vault belum dapat dibuat. Coba lagi.";
            return;
        }
        catch (IOException)
        {
            Error = "Vault tidak dapat disimpan. Periksa izin dan ruang kosong pada folder data, lalu coba lagi.";
            return;
        }

        // The pending VMK was transferred to the session; drop our reference.
        _pending = null;

        // The recovery key screen must not linger with readable key material.
        RecoveryKeyDisplay = string.Empty;
        RequestedGroup1 = RequestedGroup2 = RequestedGroup3 = string.Empty;
        TypedGroup1 = TypedGroup2 = TypedGroup3 = string.Empty;
        Acknowledged = false;

        Created?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void Cancel()
    {
        var pending = Interlocked.Exchange(ref _pending, null);
        if (pending is not null)
        {
            _service.CancelCreate(pending);
        }

        ClearSecrets();
        Cancelled?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void CopyRecoveryKey()
    {
        if (!RecoveryStage || RecoveryKeyDisplay.Length == 0)
        {
            return;
        }

        try
        {
            Clipboard.SetText(RecoveryGroups.Concatenate(new[] { RecoveryKeyDisplay }));
        }
        catch (ExternalException)
        {
            // Clipboard can be briefly held by another process; copying is best-effort.
        }
    }

    private void ClearPasswordFields()
    {
        Password = string.Empty;
        ConfirmPassword = string.Empty;
    }

    private void ClearSecrets()
    {
        ClearPasswordFields();
        RecoveryKeyDisplay = string.Empty;
        RequestedGroup1 = RequestedGroup2 = RequestedGroup3 = string.Empty;
        TypedGroup1 = TypedGroup2 = TypedGroup3 = string.Empty;
        Acknowledged = false;
        RecoveryStage = false;
        OnPropertyChanged(nameof(IsPasswordStage));
    }
}
