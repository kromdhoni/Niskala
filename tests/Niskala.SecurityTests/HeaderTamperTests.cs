using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;
using Niskala.Storage;

namespace Niskala.SecurityTests;

public sealed class HeaderTamperTests
{
    [Fact]
    public void TamperedHeaderFile_UnlockFails()
    {
        var directory = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "niskala-security-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            var manager = new VaultKeyManager(new Argon2KeyDerivation(), new AesGcmCryptoService());
            var created = manager.Create(
                "correct horse battery staple",
                new VaultCreationOptions(KdfMemoryKiB: 4096, KdfIterations: 1, KdfParallelism: 1));
            using var vmk = created.Vmk;

            var store = new FileVaultHeaderStore();
            var path = System.IO.Path.Combine(directory, "vault.header");
            store.WriteAtomic(path, created.Header);

            var bytes = File.ReadAllBytes(path);
            bytes[44] ^= 0xFF; // password salt
            File.WriteAllBytes(path, bytes);

            Assert.Throws<FormatException>(() => store.Read(path));
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
