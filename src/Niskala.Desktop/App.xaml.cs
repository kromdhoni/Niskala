using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Niskala.Application.Services;
using Niskala.Desktop.ViewModels;
using Niskala.Desktop.Views;
using Niskala.Domain.Contracts;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;
using Niskala.Storage;
using Serilog;
using Niskala.Desktop.Logging;

namespace Niskala.Desktop;

public partial class App : System.Windows.Application
{
    private static readonly string DataRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NiskalaData");

    public static IServiceProvider? Services { get; private set; }

    private VaultService? _vaultService;
    private IServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs args)
    {
        base.OnStartup(args);

        ConfigureLogging();

        try
        {
            _services = CompositionRoot.Build(DataRoot);
            Services = _services;
            _vaultService = _services.GetRequiredService<VaultService>();
        }
        catch (Exception error)
        {
            SafeLog.LogFatalFailure("Service composition failed.", error);
            MessageBox.Show(
                "Aplikasi tidak dapat dimulai. Periksa folder data NISKALA, lalu jalankan lagi.",
                "NISKALA",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        DispatcherUnhandledException += (_, e) =>
        {
            SafeLog.LogFailure("Unhandled UI exception.", e.Exception);
            MessageBox.Show(
                "Terjadi kesalahan tak terduga. Aplikasi tetap berjalan; bila berlanjut, periksa log di folder data.",
                "NISKALA",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            e.Handled = true;
        };

        ShowStartupFlow();
    }

    protected override void OnExit(ExitEventArgs args)
    {
        _vaultService?.Dispose();
        Niskala.Media.Streaming.VlcMediaPlayer.Shutdown();
        Log.CloseAndFlush();
        base.OnExit(args);
    }

    private void ShowStartupFlow()
    {
        var vaultRoot = Path.Combine(DataRoot, "vaults");
        var headers = _services!.GetRequiredService<IVaultHeaderStore>()
            .EnumerateVaultHeaders(vaultRoot);

        var readable = new List<string>();
        var unreadable = new List<string>();
        foreach (var path in headers)
        {
            if (IsReadable(path))
            {
                readable.Add(path);
            }
            else
            {
                unreadable.Add(path);
            }
        }

        if (readable.Count == 0 && unreadable.Count > 0)
        {
            MessageBox.Show(
                Niskala.Desktop.Properties.Strings.VaultUnavailable + Environment.NewLine
                + $"{unreadable.Count} vault tidak dapat dibaca. Periksa folder data Niskala, lalu jalankan lagi.",
                "NISKALA",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        if (unreadable.Count > 0)
        {
            MessageBox.Show(
                Niskala.Desktop.Properties.Strings.VaultUnavailable + Environment.NewLine
                + $"{unreadable.Count} vault lain tidak dapat dibaca dan dilewati.",
                "NISKALA",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        if (readable.Count == 0)
        {
            ShowCreate();
        }
        else if (readable.Count == 1)
        {
            ShowUnlock(readable[0]);
        }
        else
        {
            var picker = new VaultPickerWindow(readable);
            if (picker.ShowDialog() == true && picker.SelectedHeaderPath is not null)
            {
                ShowUnlock(picker.SelectedHeaderPath);
            }
            else
            {
                Shutdown(0);
            }
        }
    }

    private static bool IsReadable(string path)
    {
        try
        {
            _ = File.ReadAllBytes(path).Length;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void ShowCreate()
    {
        var viewModel = _services!.GetRequiredService<CreateVaultViewModel>();
        var window = new CreateVaultWindow(viewModel);
        viewModel.Created += (_, _) => ShowShell();
        viewModel.Cancelled += (_, _) => Shutdown(0);

        if (window.ShowDialog() != true)
        {
            Shutdown(0);
        }
    }

    private void ShowUnlock(string headerPath)
    {
        var clock = _services!.GetRequiredService<IClock>();

        var viewModel = new UnlockViewModel(_vaultService!, clock, headerPath);
        var window = new UnlockWindow(
            viewModel,
            clock,
            () => new RecoveryWindow(
                new RecoveryViewModel(_vaultService!, clock, headerPath),
                clock));

        viewModel.Unlocked += (_, _) => ShowShell();

        if (window.ShowDialog() != true)
        {
            Shutdown(0);
        }
    }

    private void ShowShell()
    {
        var viewModel = _services!.GetRequiredService<ShellViewModel>();
        var shell = new ShellWindow(viewModel, _services!.GetRequiredService<IClock>());
        viewModel.Locked += (_, _) =>
        {
            // Return to the unlock screen for the same vault.
            var headerPath = FindSingleHeader();
            if (headerPath is null)
            {
                Shutdown(0);
                return;
            }

            ShowUnlock(headerPath);
        };

        shell.ShowDialog();
    }

    private static string? FindSingleHeader()
    {
        try
        {
            var vaultRoot = Path.Combine(DataRoot, "vaults");
            var candidates = Directory.EnumerateFiles(vaultRoot, "vault.header", SearchOption.AllDirectories)
                .ToList();
            return candidates.Count == 1 ? candidates[0] : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void ConfigureLogging()
    {
        var logDirectory = Path.Combine(DataRoot, "logs");
        Directory.CreateDirectory(logDirectory);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                Path.Combine(logDirectory, "niskala-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                shared: false)
            .CreateLogger();

        Log.Information("NISKALA started (data root configured).");
    }
}
