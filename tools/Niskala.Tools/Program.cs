using System.IO;
using Niskala.Application.Services;
using Niskala.Domain.Contracts;
using Niskala.Security.Encryption;
using Niskala.Security.KeyDerivation;
using Niskala.Security.KeyManagement;
using Niskala.Storage;

namespace Niskala.Tools;

/// <summary>
/// Operator console for out-of-process vault checks (Phase 1 security tests).
/// Exit codes: 0 success, 2 failure, 1 usage error. Never prints key material.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("Usage: Niskala.Tools (unlock|recover) --header <path> (--password <text> | --key <text>)");
            return 1;
        }

        var command = args[0].ToLowerInvariant();
        string? header = null;
        string? password = null;
        string? key = null;

        for (var i = 1; i < args.Length - 1; i += 2)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--header":
                    header = args[i + 1];
                    break;
                case "--password":
                    password = args[i + 1];
                    break;
                case "--key":
                    key = args[i + 1];
                    break;
                default:
                    Console.Error.WriteLine("Unknown option " + args[i] + ".");
                    return 1;
            }
        }

        if (header is null || (command == "unlock" && password is null) || (command == "recover" && key is null))
        {
            Console.Error.WriteLine("Missing required arguments for command " + command + ".");
            return 1;
        }

        using var service = BuildService(header);
        var result = command switch
        {
            "unlock" => service.Unlock(header, password!),
            "recover" => service.Recover(header, key!),
            _ => null,
        };

        if (result is null)
        {
            Console.Error.WriteLine("Unknown command " + command + ".");
            return 1;
        }

        if (result.Success)
        {
            Console.Out.WriteLine("OK");
            return 0;
        }

        Console.Out.WriteLine("FAIL " + result.ErrorCode);
        return 2;
    }

    private static VaultService BuildService(string headerPath)
    {
        // The service needs a root; the vault directory is derived from the header path.
        var vaultDirectory = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(headerPath)))
            ?? Directory.GetCurrentDirectory();

        return new VaultService(
            new FileVaultHeaderStore(),
            new VaultKeyManager(new Argon2KeyDerivation(), new AesGcmCryptoService()),
            new AuditLog(Path.Combine(vaultDirectory, "audit-tools.log")),
            new SystemClock(),
            vaultDirectory);
    }
}
