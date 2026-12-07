using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Application.Services;
using Niskala.Application.DTOs;
using Niskala.Domain.Contracts;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// Password unlock screen logic. Error copy is generic (it never distinguishes a
/// wrong password from an unreadable header beyond the stable error code), and
/// the unlock button stays disabled while a progressive-delay penalty counts down.
/// </summary>
public partial class UnlockViewModel : ObservableObject
{
    private readonly VaultService _service;
    private readonly IClock _clock;
    private readonly string _headerPath;

    private DateTime? _retryUntilUtc;

    public event EventHandler? Unlocked;

    public event EventHandler? RecoveryRequested;

    public UnlockViewModel(VaultService service, IClock clock, string headerPath)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _headerPath = headerPath;
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UnlockCommand))]
    private string _password = string.Empty;

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UnlockCommand))]
    private int _remainingSeconds;

    public bool IsWaiting => RemainingSeconds > 0;

    private bool CanUnlock() => !IsWaiting && Password.Length > 0;

    [RelayCommand(CanExecute = nameof(CanUnlock))]
    private void Unlock()
    {
        var result = _service.Unlock(_headerPath, Password);
        Password = string.Empty;

        if (result.Success)
        {
            Error = null;
            _retryUntilUtc = null;
            RemainingSeconds = 0;
            Unlocked?.Invoke(this, EventArgs.Empty);
            return;
        }

        ApplyFailure(result);
    }

    [RelayCommand]
    private void OpenRecovery() => RecoveryRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Called by the window timer (about once per second) to refresh the countdown.
    /// </summary>
    public void Tick(DateTime utcNow)
    {
        if (_retryUntilUtc is null)
        {
            return;
        }

        var remaining = _retryUntilUtc.Value - utcNow;
        if (remaining <= TimeSpan.Zero)
        {
            _retryUntilUtc = null;
            RemainingSeconds = 0;
            Error = null;
            return;
        }

        RemainingSeconds = (int)Math.Ceiling(remaining.TotalSeconds);
    }

    private void ApplyFailure(UnlockResult result)
    {
        switch (result.ErrorCode)
        {
            case UnlockResult.RetryAfterCode:
                var delay = result.RetryAfter ?? TimeSpan.FromSeconds(1);
                _retryUntilUtc = _clock.UtcNow + delay;
                RemainingSeconds = (int)Math.Ceiling(delay.TotalSeconds);
                Error = string.Format(
                    System.Globalization.CultureInfo.CurrentCulture,
                    Properties.Strings.RetryAfterFormat,
                    RemainingSeconds);
                break;
            case UnlockResult.VaultInUse:
                Error = Properties.Strings.VaultInUse;
                break;
            case UnlockResult.InvalidFormat:
                Error = Properties.Strings.InvalidVaultFormat;
                break;
            default:
                Error = Properties.Strings.WrongPassword;
                break;
        }
    }
}
