using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Niskala.Storage.Backup;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// ViewModel Backup &amp; Restore: cadangkan vault ke file terenkripsi dan
/// pulihkan dari cadangan. (PRD §6.9)
/// </summary>
public sealed partial class BackupViewModel : ObservableObject
{
    private readonly BackupService _backupService;
    private readonly string _vaultRoot;

    public BackupViewModel(BackupService backupService, string vaultRoot)
    {
        _backupService = backupService ?? throw new ArgumentNullException(nameof(backupService));
        _vaultRoot = vaultRoot ?? throw new ArgumentNullException(nameof(vaultRoot));
    }

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _backupPassword;

    [RelayCommand]
    private void Backup()
    {
        var saveDialog = new SaveFileDialog
        {
            Title = "Simpan cadangan vault",
            Filter = "NISKALA Backup (*.niskbackup)|*.niskbackup|All files (*.*)|*.*",
            FileName = $"Niskala-Backup-{DateTime.UtcNow:yyyyMMdd-HHmmss}.niskbackup",
        };

        if (saveDialog.ShowDialog() != true)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(BackupPassword))
        {
            StatusMessage = "Masukkan password cadangan terlebih dahulu.";
            return;
        }

        IsBusy = true;
        try
        {
            _backupService.CreateBackup(saveDialog.FileName, BackupPassword);
            StatusMessage = $"Cadangan berhasil disimpan: {saveDialog.FileName}";
        }
        catch (Exception error)
        {
            StatusMessage = "Gagal membuat cadangan. Periksa lokasi dan izin folder tujuan, lalu coba lagi.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Restore()
    {
        var openDialog = new OpenFileDialog
        {
            Title = "Pilih berkas cadangan NISKALA",
            Filter = "NISKALA Backup (*.niskbackup)|*.niskbackup|All files (*.*)|*.*",
        };

        if (openDialog.ShowDialog() != true)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(BackupPassword))
        {
            StatusMessage = "Masukkan password cadangan terlebih dahulu.";
            return;
        }

        IsBusy = true;
        try
        {
            _backupService.RestoreBackup(openDialog.FileName, BackupPassword, _vaultRoot);
            StatusMessage = "Pemulihan berhasil. Silakan restart aplikasi.";
        }
        catch (Exception error)
        {
            StatusMessage = "Gagal memulihkan cadangan. Pastikan file dan password cadangan benar, lalu coba lagi.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
