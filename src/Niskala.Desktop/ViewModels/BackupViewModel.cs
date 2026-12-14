using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Niskala.Desktop.Logging;
using Niskala.Storage.Backup;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// ViewModel Cadangkan &amp; Pulihkan: membuat satu berkas cadangan
/// terenkripsi dari seluruh data aplikasi (vault, metadata, dan log audit),
/// lalu memulihkannya bila diperlukan. (PRD §6.9)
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

    [ObservableProperty]
    private bool _isFinished;

    [ObservableProperty]
    private string? _summaryTitle;

    public bool CanStart => !IsBusy;

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanStart));

    [RelayCommand]
    private async Task BackupAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var saveDialog = new SaveFileDialog
        {
            Title = "Simpan cadangan data NISKALA",
            Filter = "NISKALA Backup (*.niskbackup)|*.niskbackup|All files (*.*)|*.*",
            FileName = $"Niskala-Backup-{DateTime.UtcNow:yyyyMMdd-HHmmss}.niskbackup",
        };

        if (saveDialog.ShowDialog() != true)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(BackupPassword))
        {
            StatusMessage = "Masukkan password cadangan terlebih dahulu. Password ini yang membuka berkas cadangan.";
            return;
        }

        IsBusy = true;
        IsFinished = false;
        SummaryTitle = null;
        StatusMessage = "Membuat cadangan di latar belakang — Anda tetap bisa memakai aplikasi.";

        try
        {
            var password = BackupPassword;
            var path = saveDialog.FileName;

            await Task.Run(() => _backupService.CreateBackup(path, password))
                .ConfigureAwait(true);

            SummaryTitle = "Cadangan selesai";
            StatusMessage = $"Cadangan lengkap disimpan ke {path}. Simpan password cadangan — tanpa password itu berkas tidak dapat dipulihkan.";
            IsFinished = true;
        }
        catch (Exception error)
        {
            SafeLog.LogFailure("Membuat cadangan", error);
            SummaryTitle = "Cadangan gagal";
            StatusMessage = "Gagal membuat cadangan. Periksa lokasi dan izin folder tujuan, lalu coba lagi.";
            IsFinished = true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RestoreAsync()
    {
        if (IsBusy)
        {
            return;
        }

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
            StatusMessage = "Masukkan password cadangan terlebih dahulu. Password ini yang membuka berkas cadangan.";
            return;
        }

        IsBusy = true;
        IsFinished = false;
        SummaryTitle = null;
        StatusMessage = "Memulihkan cadangan di latar belakang — jangan tutup aplikasi sampai selesai.";

        try
        {
            var password = BackupPassword;
            var path = openDialog.FileName;

            await Task.Run(() => _backupService.RestoreBackup(path, password, _vaultRoot))
                .ConfigureAwait(true);

            SummaryTitle = "Pemulihan selesai";
            StatusMessage = "Data aplikasi berhasil dipulihkan. Tutup lalu buka kembali NISKALA agar seluruh data dimuat ulang.";
            IsFinished = true;
        }
        catch (Exception error)
        {
            SafeLog.LogFailure("Memulihkan cadangan", error);
            SummaryTitle = "Pemulihan gagal";
            StatusMessage = "Gagal memulihkan cadangan. Pastikan berkas cadangan dan password benar, lalu coba lagi.";
            IsFinished = true;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
