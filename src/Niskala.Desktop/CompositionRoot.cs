using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Niskala.Application.Services;
using Niskala.Desktop.ViewModels;
using Niskala.Domain.Contracts;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;
using Niskala.Storage;

namespace Niskala.Desktop;

/// <summary>
/// Wires the Phase 1 object graph: one vault root, one audit log, one session.
/// </summary>
public static class CompositionRoot
{
    public static IServiceProvider Build(string dataRoot)
    {
        Directory.CreateDirectory(dataRoot);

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
        services.AddSingleton<CreateVaultViewModel>();

        return services.BuildServiceProvider();
    }
}
