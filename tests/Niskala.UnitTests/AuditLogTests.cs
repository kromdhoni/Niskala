using System.Security.Cryptography;
using System.Text;
using Niskala.Domain.Contracts;
using Niskala.Domain.Enums;
using Niskala.Storage;

namespace Niskala.UnitTests;

public sealed class AuditLogTests
{
    private static readonly DateTime Start = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    [Fact]
    public void Append_WritesChainedLine_WithExpectedFormat()
    {
        using var temp = new TempDir();
        var path = temp.PathOf("audit", "audit.log");
        var log = new AuditLog(path, new FakeClock(Start));

        log.Append(AuditEventType.VaultCreated, "vault=abc");

        var lines = File.ReadAllLines(path);
        Assert.Single(lines);

        var parts = lines[0].Split('|');
        Assert.Equal(5, parts.Length);
        Assert.StartsWith("2026-01-02T03:04:05", parts[0]);
        Assert.EndsWith("Z", parts[0]);
        Assert.Equal("vault.created", parts[1]);
        Assert.Equal("vault=abc", parts[2]);
        Assert.Equal(new string('0', 64), parts[3]);
        Assert.Equal(ComputeHash(parts[0], parts[1], parts[2], parts[3]), parts[4]);
        Assert.True(log.VerifyChain());
    }

    [Fact]
    public void Append_SecondLine_LinksToPreviousHash()
    {
        using var temp = new TempDir();
        var path = temp.PathOf("audit.log");
        var clock = new FakeClock(Start);
        var log = new AuditLog(path, clock);

        log.Append(AuditEventType.VaultCreated, "vault=abc");
        clock.Advance(TimeSpan.FromSeconds(1));
        log.Append(AuditEventType.AuthSuccess, "vault=abc");

        var lines = File.ReadAllLines(path);
        Assert.Equal(2, lines.Length);

        var first = lines[0].Split('|');
        var second = lines[1].Split('|');

        Assert.Equal(first[4], second[3]);
        Assert.Equal(ComputeHash(second[0], second[1], second[2], second[3]), second[4]);
        Assert.Equal("auth.success", second[1]);
        Assert.True(log.VerifyChain());
    }

    [Fact]
    public void VerifyChain_MissingOrEmptyFile_IsTrue()
    {
        using var temp = new TempDir();
        var path = temp.PathOf("audit.log");

        Assert.True(new AuditLog(path, new FakeClock(Start)).VerifyChain());

        File.WriteAllText(path, string.Empty);
        Assert.True(new AuditLog(path, new FakeClock(Start)).VerifyChain());
    }

    [Fact]
    public void AuditChain_VerifyAfterTamper_Fails()
    {
        using var temp = new TempDir();
        var path = temp.PathOf("audit.log");
        var log = new AuditLog(path, new FakeClock(Start));
        log.Append(AuditEventType.VaultCreated, "vault=abc");
        log.Append(AuditEventType.AuthSuccess, "vault=abc");

        Assert.True(log.VerifyChain());

        var lines = File.ReadAllLines(path);
        lines[0] = lines[0].Replace("vault.created", "vault.createst");
        File.WriteAllLines(path, lines);

        Assert.False(log.VerifyChain());
    }

    [Fact]
    public void VerifyChain_TruncatedFile_Fails()
    {
        using var temp = new TempDir();
        var path = temp.PathOf("audit.log");
        var log = new AuditLog(path, new FakeClock(Start));
        log.Append(AuditEventType.VaultCreated, "vault=abc");

        var content = File.ReadAllText(path);
        File.WriteAllText(path, content.Substring(0, content.Length - 5));

        Assert.False(log.VerifyChain());
    }

    [Fact]
    public void VerifyChain_MalformedLine_ReturnsFalse_WithoutThrowing()
    {
        using var temp = new TempDir();
        var path = temp.PathOf("audit.log");
        var log = new AuditLog(path, new FakeClock(Start));
        log.Append(AuditEventType.VaultCreated, "vault=abc");

        File.AppendAllText(path, "not a valid audit line" + Environment.NewLine);

        Assert.False(log.VerifyChain());
    }

    [Fact]
    public void VerifyChain_BrokenLink_Fails()
    {
        using var temp = new TempDir();
        var path = temp.PathOf("audit.log");
        var log = new AuditLog(path, new FakeClock(Start));
        log.Append(AuditEventType.VaultCreated, "vault=abc");
        log.Append(AuditEventType.AuthSuccess, "vault=abc");

        var lines = File.ReadAllLines(path);
        var second = lines[1].Split('|');
        second[3] = new string('f', 64);
        lines[1] = string.Join('|', second);
        File.WriteAllLines(path, lines);

        Assert.False(log.VerifyChain());
    }

    [Fact]
    public void Append_SanitizesDelimiters_AndKeepsOneLinePerEntry()
    {
        using var temp = new TempDir();
        var path = temp.PathOf("audit.log");
        var log = new AuditLog(path, new FakeClock(Start));

        log.Append(AuditEventType.AuthFailure, "line1\nline2|pipe");

        var lines = File.ReadAllLines(path);
        Assert.Single(lines);
        Assert.DoesNotContain('\n', lines[0]);
        Assert.DoesNotContain('\r', lines[0]);
        Assert.Equal(5, lines[0].Split('|').Length);
        Assert.True(log.VerifyChain());
    }

    private static string ComputeHash(string timestamp, string type, string detail, string previousHash)
    {
        var payload = string.Join('|', timestamp, type, detail, previousHash);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }

    private sealed class TempDir : IDisposable
    {
        public TempDir()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "niskala-p4-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string PathOf(params string[] segments)
        {
            var combined = new List<string> { Path };
            combined.AddRange(segments);
            return System.IO.Path.Combine(combined.ToArray());
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private sealed class FakeClock : IClock
    {
        public FakeClock(DateTime utcNow)
        {
            UtcNow = utcNow;
        }

        public DateTime UtcNow { get; set; }

        public void Advance(TimeSpan delta)
        {
            UtcNow += delta;
        }
    }
}
