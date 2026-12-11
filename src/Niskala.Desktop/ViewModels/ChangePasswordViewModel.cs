using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Niskala.Application.Services;
using Niskala.Application.DTOs;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// ViewModel ganti password vault: password lama diungganti dengan yang baru,
/// VMK di-wrap ulang dengan KEK baru (media tidak di-enkripsi ulang).
/// </summary>
public sealed partial class ChangePasswordViewModel : ObservableObject
{
    private readonly VaultService _service;

    public ChangePasswordViewModel(VaultService service)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
    }

    [ObservableProperty]
    private string? _currentPassword;

    [ObservableProperty]
    private string? _newPassword;

    [ObservableProperty]
    private string? _confirmPassword;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private bool _isBusy;

    [RelayCommand]
    private void ChangePassword()
    {
        if (string.IsNullOrWhiteSpace(CurrentPassword) ||
            string.IsNullOrWhiteSpace(NewPassword) ||
            string.IsNullOrWhiteSpace(ConfirmPassword))
        {
            StatusMessage = "Semua kolom harus diisi.";
            return;
        }

        if (NewPassword != ConfirmPassword)
        {
            StatusMessage = "Password baru dan konfirmasi tidak cocok.";
            return;
        }

        IsBusy = true;
        try
        {
            var result = _service.ChangePassword(CurrentPassword, NewPassword);
            if (result.Success)
            {
                StatusMessage = "Password berhasil diubah.";
                CurrentPassword = string.Empty;
                NewPassword = string.Empty;
                ConfirmPassword = string.Empty;
            }
            else
            {
                StatusMessage = result.ErrorCode switch
                {
                    UnlockResult.InvalidCredentials => "Password lama salah.",
                    UnlockResult.RetryAfterCode =>
                        $"Terlalu banyak percobaan. Coba lagi dalam {result.RetryAfter?.TotalSeconds ?? 0} detik.",
                    _ => "Gagal mengubah password."
                };
            }
        }
        catch (Exception error)
        {
            StatusMessage = "Gagal mengubah password. Periksa password lama Anda, lalu coba lagi.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
