using System.Diagnostics;
using System.IO;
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

        var failures = 0;
        foreach (var framework in options.Frameworks)
        {
            foreach (var scenario in options.Scenarios)
            {
                var scenarioDir = Path.Combine(options.ArtifactsDir!, framework + "-" + scenario);
                Console.Out.WriteLine("[matrix] " + framework + " " + scenario + " -> " + scenarioDir);
                failures += RunChild(options, framework, scenario);
            }
        }

        Console.Out.WriteLine("[matrix] complete, failures=" + failures);
        return failures == 0 ? 0 : 2;
    }

    private static int RunChild(CliOptions options, string framework, string scenario)
    {
        var scenarioDir = Path.Combine(options.ArtifactsDir!, framework + "-" + scenario);
        var startInfo = new ProcessStartInfo
        {
            FileName = Environment.ProcessPath ?? "SpikeRunner.exe",
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("--framework");
        startInfo.ArgumentList.Add(framework);
        startInfo.ArgumentList.Add("--scenario");
        startInfo.ArgumentList.Add(scenario);
        startInfo.ArgumentList.Add("--media-dir");
        startInfo.ArgumentList.Add(options.MediaDir!);
        startInfo.ArgumentList.Add("--artifacts");
        startInfo.ArgumentList.Add(options.ArtifactsDir!);

        using var child = Process.Start(startInfo)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        if (!child.WaitForExit((int)TimeSpan.FromMinutes(8).TotalMilliseconds))
        {
            child.Kill(entireProcessTree: true);
            Console.Error.WriteLine("[matrix] child timed out: " + framework + " " + scenario);
            WriteCrashResult(options.ArtifactsDir!, framework, scenario, -1, "child timed out after 8 min");
            return 1;
        }

        var exit = child.ExitCode;
        Console.Out.WriteLine("[matrix] child exit " + exit + " for " + framework + " " + scenario);
        if (exit != 0 && !File.Exists(Path.Combine(scenarioDir, "result.json")))
        {
            WriteCrashResult(options.ArtifactsDir!, framework, scenario, exit, "child exited without result.json (likely native crash)");
            return 1;
        }

        return exit == 0 ? 0 : 1;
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
            var leakTempRoot = Path.Combine(
                Path.GetTempPath(),
                "niskala-spike-leak-" + options.Framework + "-" + options.Scenario);
            var result = ScenarioMatrix.Execute(
                options.Framework!, options.Scenario!, media, scenarioDir, leakTempRoot, log);
            Console.Out.WriteLine(
                "[runner] " + options.Framework + " " + options.Scenario + " exit=" + result.ExitCode +
                " findings=" + result.Findings.Count + " notes=" + result.Notes.Count);
            return result.ExitCode;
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
            rows.Add(new Dictionary<string, object>
            {
                ["framework"] = root.GetProperty("framework").GetString() ?? "?",
                ["scenario"] = root.GetProperty("scenario").GetString() ?? "?",
                ["exitCode"] = root.GetProperty("exitCode").GetInt32(),
                ["findingCount"] = root.GetProperty("findings").GetArrayLength(),
                ["peakMemoryMb"] = root.GetProperty("memorySamplesMb").EnumerateArray()
                    .Select(v => v.GetDouble()).DefaultIfEmpty(0).Max(),
                ["throughputNote"] = FirstNoteContaining(root, "throughput"),
                ["lockNote"] = FirstNoteContaining(root, "PlaybackStopped"),
                ["corruptionNote"] = FirstNoteContaining(root, "no crash observed"),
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
