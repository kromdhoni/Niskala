using Microsoft.Extensions.DependencyInjection;
using Niskala.Desktop;
using Niskala.Desktop.ViewModels;

namespace Niskala.UnitTests;

/// <summary>
/// Composition root tests: every ViewModel registered in the DI container
/// must be resolvable. BackupViewModel needs a string vaultRoot; if it is
/// not registered explicitly, DI throws "Unable to resolve service for type
/// 'System.String'" and the Shell window crashes at startup.
/// </summary>
public sealed class CompositionRootTests
{
    [Fact]
    public void CompositionRoot_ResolvesBackupViewModel()
    {
        var root = Path.Combine(Path.GetTempPath(), "niskala-di-" + Guid.NewGuid().ToString("N"));
        try
        {
            // Arrange
            var services = CompositionRoot.Build(root);

            // Act
            var vm = services.GetRequiredService<BackupViewModel>();

            // Assert
            Assert.NotNull(vm);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

}
