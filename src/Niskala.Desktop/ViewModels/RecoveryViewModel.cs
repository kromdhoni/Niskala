using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Application.Services;
using Niskala.Application.DTOs;
using Niskala.Domain.Contracts;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// Recovery-key unlock screen logic. The input accepts the formatted display
/// (spaces, hyphens, lowercase); normalisation is delegated to the codec. The
/// same progressive-delay policy as the password screen applies.
/// </summary>
public partial class RecoveryViewModel : ObservableObject
{
    private readonly VaultService _service;
    private readonly IClock _clock;
    private readonly string _headerPath;

    private DateTime? _retryUntilUtc;

    public event EventHandler? Unlocked;

    public RecoveryViewModel(VaultService service, IClock clock, string headerPath)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _headerPath = headerPath;
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RecoverCommand))]
    private string _recoveryKeyInput = string.Empty;

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RecoverCommand))]
    private int _remainingSeconds;

    public bool IsWaiting => RemainingSeconds > 0;

    private bool CanRecover() => !IsWaiting && RecoveryKeyInput.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanRecover))]
    private void Recover()
    {
        var result = _service.Recover(_headerPath, RecoveryKeyInput);
        RecoveryKeyInput = string.Empty;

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
                Error = Properties.Strings.WrongRecoveryKey;
                break;
        }
    }
}
