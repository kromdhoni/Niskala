using CommunityToolkit.Mvvm.ComponentModel;
using System.IO;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// ViewModel untuk halaman Pengaturan: preferensi tampilan, storage, aplikasi, dan privasi.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    [ObservableProperty]
    private string _appName = "NISKALA";

    [ObservableProperty]
    private string _appVersion = DeriveVersion();

    private static string DeriveVersion()
    {
        var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        return version is null ? "1.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
    }

    [ObservableProperty]
    private string _dataLocation = "";

    [ObservableProperty]
    private string _vaultStatus = "Tidak ada vault";

    [ObservableProperty]
    private bool _autoLockEnabled = true;

    [ObservableProperty]
    private int _idleTimeoutMinutes = 5;

    public SettingsViewModel()
    {
        // TODO: Muat pengaturan dari konfigurasi aplikasi
        var dataRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NiskalaData");
        DataLocation = dataRoot;

        // Cek apakah ada vault
        var vaultRoot = Path.Combine(dataRoot, "vaults");
        if (Directory.Exists(vaultRoot))
        {
            var headers = Directory.GetFiles(vaultRoot, "vault.header", SearchOption.AllDirectories);
            VaultStatus = headers.Length > 0 ? $"{headers.Length} vault ditemukan" : "Tidak ada vault";
        }
    }
}
