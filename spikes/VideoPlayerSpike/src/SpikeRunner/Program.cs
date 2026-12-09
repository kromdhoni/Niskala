using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Spike.Core;

namespace SpikeRunner;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static int Main(string[] args)
    {
        var options = Cli.Parse(args);
        if (options is null)
        {
            Console.Error.WriteLine(
                "Usage: SpikeRunner prep --media-dir <dir> [--large-bytes N] | " +
                "matrix --media-dir <dir> --artifacts <dir> [--frameworks A,B] [--scenarios S1,..] | " +
                "run --framework A|B --scenario Sx --media-dir <dir> --artifacts <dir> | " +
                "report --artifacts <dir>");
            return 1;
        }

        Console.Out.WriteLine("[runner] command=" + options.Command);
        return options.Command switch
        {
            "prep" => RunPrep(options),
            "matrix" => RunMatrix(options),
            "run" => RunSingle(options),
            "report" => RunReport(options),
            _ => 1,
        };
    }

    private static int RunPrep(CliOptions options)
    {
        var manifest = MediaPrep.Prepare(options.MediaDir!, options.LargeBytes, Console.Out);
        Console.Out.WriteLine("[runner] prep complete: " + manifest.Items.Count + " entries");
        return 0;
    }

    private static int RunMatrix(CliOptions options)
    {
        var media = MediaPrep.Prepare(options.MediaDir!, options.LargeBytes, Console.Out);
        Directory.CreateDirectory(options.ArtifactsDir!);

        // Run scenarios in-process: scenario child-spawning hit native-library
        // resolution problems (WorkingDirectory = bin output dir). In-process
        // execution keeps the same result.json/evidence contract and records
        // exceptions per scenario instead of losing them to a crashing child.
        var failures = 0;
        foreach (var framework in options.Frameworks)
        {
            foreach (var scenario in options.Scenarios)
            {
                var scenarioDir = Path.Combine(options.ArtifactsDir!, framework + "-" + scenario);
                Console.Out.WriteLine("[matrix] " + framework + " " + scenario + " -> " + scenarioDir);
                failures += RunInProcess(options, media, framework, scenario);
            }
        }

        Console.Out.WriteLine("[matrix] complete, failures=" + failures);
        return failures == 0 ? 0 : 2;
    }

    private static int RunInProcess(CliOptions options, MediaManifest media, string framework, string scenario)
    {
        var scenarioDir = Path.Combine(options.ArtifactsDir!, framework + "-" + scenario);
        Directory.CreateDirectory(scenarioDir);
        var now = DateTime.UtcNow;
        RunResult result;
        try
        {
            var leakTempRoot = Path.Combine(
                Path.GetTempPath(),
                "niskala-spike-leak-" + framework + "-" + scenario);
            var logPath = Path.Combine(scenarioDir, "run.log");
            using (var log = new StreamWriter(logPath, append: false))
            {
                result = ScenarioMatrix.Execute(
                    framework, scenario, media, scenarioDir, leakTempRoot, log);
            }
        }
        catch (Exception error)
        {
            result = new RunResult(
                framework, scenario, now, DateTime.UtcNow,
                Marshal.GetHRForException(error), [], [], ["child exception: " + error]);
        }

        Console.Out.WriteLine(
            "[matrix] " + framework + " " + scenario + " exit=" + result.ExitCode +
            " findings=" + result.Findings.Count + " notes=" + result.Notes.Count);
        return result.ExitCode == 0 ? 0 : 1;
    }

    private static void WriteCrashResult(string artifactsDir, string framework, string scenario, int exitCode, string note)
    {
        var scenarioDir = Path.Combine(artifactsDir, framework + "-" + scenario);
        Directory.CreateDirectory(scenarioDir);
        var now = DateTime.UtcNow;
        var result = new RunResult(framework, scenario, now, now, exitCode, [], [], [note]);
        File.WriteAllText(
            Path.Combine(scenarioDir, "result.json"),
            JsonSerializer.Serialize(result, JsonOptions));
    }

    private static int RunSingle(CliOptions options)
    {
        var media = MediaPrep.Load(options.MediaDir!);
        if (media.Items.Count == 0)
        {
            Console.Error.WriteLine("[runner] manifest missing; run prep first");
            return 1;
        }

        var scenarioDir = Path.Combine(options.ArtifactsDir!, options.Framework + "-" + options.Scenario);
        var logPath = Path.Combine(scenarioDir, "run.log");
        Directory.CreateDirectory(scenarioDir);

        using (var log = new StreamWriter(logPath, append: false))
        {
            var now = DateTime.UtcNow;
            RunResult result;
            try
            {
                var leakTempRoot = Path.Combine(
                    Path.GetTempPath(),
                    "niskala-spike-leak-" + options.Framework + "-" + options.Scenario);
                result = ScenarioMatrix.Execute(
                    options.Framework!, options.Scenario!, media, scenarioDir, leakTempRoot, log);
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("[runner] child exception: " + error);
                result = new RunResult(
                    options.Framework!, options.Scenario!, now, DateTime.UtcNow,
                    Marshal.GetHRForException(error), [], [], ["child exception: " + error]);
            }

            Console.Out.WriteLine(
                "[runner] " + options.Framework + " " + options.Scenario + " exit=" + result.ExitCode +
                " findings=" + result.Findings.Count + " notes=" + result.Notes.Count);
            return result.ExitCode == 0 ? 0 : 1;
        }
    }

    private static int RunReport(CliOptions options)
    {
        var artifactsDir = options.ArtifactsDir!;
        var rows = new List<Dictionary<string, object>>();

        foreach (var dir in Directory.GetDirectories(artifactsDir))
        {
            var resultPath = Path.Combine(dir, "result.json");
            if (!File.Exists(resultPath))
            {
                continue;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(resultPath));
            var root = document.RootElement;

            static string? GetString(JsonElement root, string name) =>
                root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            static int GetInt32(JsonElement root, string name) =>
                root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number ? e.GetInt32() : 0;
            static int GetArrayLength(JsonElement root, string name) =>
                root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Array ? e.GetArrayLength() : 0;
            static double PeakMemory(JsonElement root)
            {
                if (!root.TryGetProperty("MemorySamplesMb", out var e) || e.ValueKind != JsonValueKind.Array)
                {
                    return 0;
                }

                var values = e.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0d);
                return values.DefaultIfEmpty(0).Max();
            }
            static string FirstNote(JsonElement root, string needle)
            {
                if (!root.TryGetProperty("Notes", out var e) || e.ValueKind != JsonValueKind.Array)
                {
                    return string.Empty;
                }

                foreach (var note in e.EnumerateArray())
                {
                    var value = note.GetString() ?? string.Empty;
                    if (value.Contains(needle, StringComparison.OrdinalIgnoreCase))
                    {
                        return value;
                    }
                }

                return string.Empty;
            }

            rows.Add(new Dictionary<string, object>
            {
                ["framework"] = GetString(root, "Framework") ?? GetString(root, "framework") ?? "?",
                ["scenario"] = GetString(root, "Scenario") ?? GetString(root, "scenario") ?? "?",
                ["exitCode"] = GetInt32(root, "ExitCode"),
                ["findingCount"] = GetArrayLength(root, "Findings"),
                ["peakMemoryMb"] = PeakMemory(root),
                ["throughputNote"] = FirstNote(root, "throughput"),
                ["lockNote"] = FirstNote(root, "PlaybackStopped"),
                ["corruptionNote"] = FirstNote(root, "no crash observed"),
            });
        }

        var report = new Dictionary<string, object>
        {
            ["generatedUtc"] = DateTime.UtcNow.ToString("O"),
            ["rows"] = rows,
        };
        var reportPath = Path.Combine(artifactsDir, "report.json");
        File.WriteAllText(reportPath, JsonSerializer.Serialize(report, JsonOptions));
        Console.Out.WriteLine("[runner] report -> " + reportPath + " (" + rows.Count + " rows)");
        return 0;
    }

    private static string FirstNoteContaining(JsonElement root, string needle)
    {
        foreach (var note in root.GetProperty("notes").EnumerateArray())
        {
            var value = note.GetString() ?? string.Empty;
            if (value.Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        return string.Empty;
    }
}
