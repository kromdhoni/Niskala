using System.Diagnostics;
using Niskala.Security.KeyDerivation;
using Xunit;
using Xunit.Abstractions;

namespace Niskala.PerformanceTests;

public sealed class Argon2BenchmarkTests
{
    private readonly ITestOutputHelper _output;

    public Argon2BenchmarkTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void Argon2Benchmark_64MiB3Iter2Parallel_Under3s()
    {
        const uint memoryKiB = 65536;
        const uint iterations = 3;
        const uint parallelism = 2;
        var salt = new byte[32];
        Random.Shared.NextBytes(salt);

        var kdf = new Argon2KeyDerivation();

        // Warm-up (JIT + page cache).
        kdf.DeriveKey("warm-up", salt, memoryKiB, iterations, parallelism);

        var durations = new List<TimeSpan>(3);
        for (var run = 0; run < 3; run++)
        {
            var stopwatch = Stopwatch.StartNew();
            var key = kdf.DeriveKey("benchmark-password", salt, memoryKiB, iterations, parallelism);
            stopwatch.Stop();
            Assert.Equal(32, key.Length);
            durations.Add(stopwatch.Elapsed);
        }

        durations.Sort();
        var median = durations[1];
        foreach (var duration in durations)
        {
            _output.WriteLine($"Argon2id 64MiB/3/2: {duration.TotalSeconds:F2}s");
        }

        _output.WriteLine($"median: {median.TotalSeconds:F2}s (target <= 3s; machine baseline ~0.86s)");

        Assert.True(
            median <= TimeSpan.FromSeconds(3),
            $"Argon2id median derivation took {median.TotalSeconds:F2}s, above the 3s target.");
    }
}
