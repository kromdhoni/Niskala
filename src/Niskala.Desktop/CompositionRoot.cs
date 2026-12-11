using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Niskala.Application.Services;
using Niskala.Desktop.ViewModels;
using Niskala.Domain.Contracts;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;
using Niskala.Security.MemoryProtection;
using Niskala.Storage;
using Niskala.Storage.Backup;
using Niskala.Storage.Database;
using Niskala.Storage.ObjectStorage;

namespace Niskala.Desktop;

/// <summary>
/// Wires the Phase 1+2 object graph: one vault root, one audit log, one session.
/// ObjectStorageService is created lazily after unlock (it needs the live VMK from
/// the session), so it is exposed as a factory <see cref="Func{ISecureBuffer,
/// ObjectStorageService}"/>.
/// </summary>
public static class CompositionRoot
{
    public static IServiceProvider Build(string dataRoot)
    {
        // Ensure all required subdirectories exist so SQLite and file storage
        // can create files without throwing "unable to open database file".
        Directory.CreateDirectory(dataRoot);
        Directory.CreateDirectory(Path.Combine(dataRoot, "database"));
        Directory.CreateDirectory(Path.Combine(dataRoot, "vaults"));
        Directory.CreateDirectory(Path.Combine(dataRoot, "objects"));
        Directory.CreateDirectory(Path.Combine(dataRoot, "audit"));

        // Inisialisasi skema vault.db sejak awal (tabel objects/categories,
        // migrasi kolom, WAL). Tanpa ini INSERT metadata impor gagal dengan
        // "no such table" dan tertelan catch — file .nisk tersimpan tapi
        // statistik dashboard selalu 0.
        using (new VaultDbContext(new SqliteDbConnectionFactory(Path.Combine(dataRoot, "database", "vault.db"))))
        {
        }

        var services = new ServiceCollection();

        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton(new AuditLog(Path.Combine(dataRoot, "audit", "audit.log")));
        services.AddSingleton(sp => new VaultKeyManager(
            new Argon2KeyDerivation(),
            new AesGcmCryptoService()));
        services.AddSingleton<IVaultHeaderStore, FileVaultHeaderStore>();
        services.AddSingleton(new IdleLockController());
        services.AddSingleton(sp => new VaultService(
            sp.GetRequiredService<IVaultHeaderStore>(),
            sp.GetRequiredService<VaultKeyManager>(),
            sp.GetRequiredService<AuditLog>(),
            sp.GetRequiredService<IClock>(),
            dataRoot));

        // ObjectStorageService butuh VMK live dari sesi, jadi dibuat lewat factory
        // yang dipanggil ShellViewModel setelah unlock.
        services.AddSingleton<Func<ISecureBuffer, ObjectStorageService>>(sp => vmk =>
        {
            var objectsRoot = Path.Combine(dataRoot, "objects");
            var crypto = new AesGcmCryptoService();
            var metaStore = new EncryptedObjectStore(
                new SqliteDbConnectionFactory(Path.Combine(dataRoot, "database", "vault.db")),
                crypto,
                vmk);
            return new ObjectStorageService(objectsRoot, metaStore,
                sp.GetRequiredService<VaultKeyManager>(), vmk,
                new SqliteDbConnectionFactory(Path.Combine(dataRoot, "database", "vault.db")), crypto);
        });

        services.AddSingleton<CreateVaultViewModel>();
        services.AddTransient<ShellViewModel>();
        services.AddTransient<ImportViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient(sp =>
        {
            var crypto = new AesGcmCryptoService();
            return new BackupService(Path.Combine(dataRoot, "vaults"), crypto);
        });
        // BackupViewModel needs a vaultRoot string that is not a service in the
        // container. Build it explicitly so ShellViewModel can be resolved.
        services.AddTransient(sp => new BackupViewModel(
            sp.GetRequiredService<BackupService>(),
            Path.Combine(dataRoot, "vaults")));
        services.AddTransient<ChangePasswordViewModel>();
        services.AddTransient<TrashViewModel>();

        return services.BuildServiceProvider();
    }
}
