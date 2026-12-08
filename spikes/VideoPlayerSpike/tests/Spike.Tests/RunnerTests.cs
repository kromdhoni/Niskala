using System.IO;
using System.Text.Json;
using Spike.Core;
using SpikeRunner;
using Xunit.Abstractions;

namespace Spike.Tests;

public sealed class RunnerTests
{
    [Fact]
    public void Cli_ParsesCommands()
    {
        var prep = Cli.Parse(["prep", "--media-dir", @"C:\tmp media", "--large-bytes", "1000"]);
        Assert.NotNull(prep);
        Assert.Equal("prep", prep!.Command);
        Assert.Equal(@"C:\tmp media", prep.MediaDir);
        Assert.Equal(1000, prep.LargeBytes);

        var matrix = Cli.Parse(["matrix", "--media-dir", "m", "--artifacts", "a", "--frameworks", "a,B", "--scenarios", "s1,s10"]);
        Assert.NotNull(matrix);
        Assert.Equal(["A", "B"], matrix!.Frameworks);
        Assert.Equal(["S1", "S10"], matrix.Scenarios);

        var run = Cli.Parse(["run", "--framework", "A", "--scenario", "S5", "--media-dir", "m", "--artifacts", "a"]);
        Assert.NotNull(run);
        Assert.Equal("A", run!.Framework);
        Assert.Equal("S5", run.Scenario);

        var report = Cli.Parse(["report", "--artifacts", "a"]);
        Assert.NotNull(report);
        Assert.Equal("report", report!.Command);

        // Missing required options must be rejected.
        Assert.Null(Cli.Parse(["matrix", "--media-dir", "m"]));
        Assert.Null(Cli.Parse(["bogus"]));
    }

    [Fact]
    public void Tamper_FlipByte_ProducesAuthFailure()
    {
        var temp = Path.Combine(Path.GetTempPath(), "niskala-runner-tamper-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var plaintextBytes = new byte[5 * 1024 * 1024];
            Random.Shared.NextBytes(plaintextBytes);
            var plaintext = new MemoryStream(plaintextBytes);
            var containerPath = Path.Combine(temp, "x.container");
            var (identity, dek) = ChunkedEncryptor.CreateIdentity();
            using (var destination = new FileStream(containerPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                ChunkedEncryptor.Encrypt(plaintext, destination, dek, identity);
            }

            var tampered = File.ReadAllBytes(containerPath);
            tampered[tampered.Length / 2] ^= 0xFF;
            var tamperedPath = Path.Combine(temp, "tampered.container");
            File.WriteAllBytes(tamperedPath, tampered);

            Assert.Throws<IOException>(() =>
            {
                using var stream = ChunkedEncryptor.OpenRead(tamperedPath, dek);
                var buffer = new byte[64 * 1024];
                while (stream.Read(buffer, 0, buffer.Length) > 0)
                {
                }
            });
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public void S10_ControlLeak_IsDetectedByScanner()
    {
        var leakRoot = Path.Combine(Path.GetTempPath(), "niskala-runner-leak-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(leakRoot);
        try
        {
            var canary = Canary.CreatePattern();
            var controlPath = Path.Combine(leakRoot, "control.bin");
            File.WriteAllBytes(controlPath, canary);

            var scan = new LeakScanner(
                [new ScanRoot(ScanRootKind.FileSystem, leakRoot)],
                canary,
                "control.bin",
                []).Scan();

            Assert.Contains(scan.Findings, f => f.Kind == "Canary");
        }
        finally
        {
            Directory.Delete(leakRoot, recursive: true);
        }
    }

    [Fact]
    public void Logs_ContainNoUserPaths()
    {
        var temp = Path.Combine(Path.GetTempPath(), "niskala-runner-sanitize-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var media = new MediaManifest(new Dictionary<string, MediaEntry>(StringComparer.OrdinalIgnoreCase)
            {
                ["small"] = new MediaEntry(
                    "small",
                    Path.Combine(temp, "media", "small.avi"),
                    Path.Combine(temp, "media", "small.container"),
                    "AAAA",
                    Guid.NewGuid().ToString(),
                    Guid.NewGuid().ToString(),
                    "BBBB",
                    1,
                    2,
                    "cc"),
            });

            var sanitized = ScenarioMatrix.Sanitize(
                "failed reading " + Path.Combine(Path.GetTempPath(), "secret", "other.bin") + " and " + media.Items["small"].PlainPath,
                media,
                Path.Combine(temp, "watch"),
                Path.Combine(temp, "leak"));

            // Media dir and watch roots are spike roots: allowed to appear (redacted to <spike-root>).
            Assert.DoesNotContain(media.Items["small"].PlainPath, sanitized);

            // Any other %TEMP% path (user paths outside the spike) must be reduced.
            Assert.DoesNotContain(Path.Combine(Path.GetTempPath(), "secret"), sanitized);
            Assert.Contains("<user-temp>", sanitized);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public void ResultJson_SchemaRoundtrip()
    {
        var result = new RunResult(
            "A", "S5", DateTime.UtcNow, DateTime.UtcNow.AddSeconds(3), 0,
            ["scan: Canary detail"], [120.5, 130.25], ["S5 PlaybackStopped=True at 2100 ms"]);

        var json = JsonSerializer.Serialize(result);
        var back = JsonSerializer.Deserialize<RunResult>(json);

        Assert.NotNull(back);
        Assert.Equal(result.Framework, back!.Framework);
        Assert.Equal(result.Scenario, back.Scenario);
        Assert.Equal(result.ExitCode, back.ExitCode);
        Assert.Equal(result.Findings, back.Findings);
        Assert.Equal(result.MemorySamplesMb, back.MemorySamplesMb);
        Assert.Equal(result.Notes, back.Notes);
    }
}
