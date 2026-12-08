using System.IO;

namespace SpikeRunner;

public sealed record CliOptions(
    string Command,
    string? MediaDir,
    string? ArtifactsDir,
    long LargeBytes,
    IReadOnlyList<string> Frameworks,
    IReadOnlyList<string> Scenarios,
    string? Framework,
    string? Scenario);

/// <summary>
/// Parses the SpikeRunner command line. No secrets are ever accepted here.
/// </summary>
public static class Cli
{
    public static CliOptions? Parse(string[] args)
    {
        if (args.Length == 0)
        {
            return null;
        }

        var command = args[0].ToLowerInvariant();
        string? mediaDir = null;
        string? artifactsDir = null;
        var largeBytes = 2L * 1024 * 1024 * 1024;
        IReadOnlyList<string> frameworks = [Frameworks.LibVlc];
        IReadOnlyList<string> scenarios = ScenarioMatrix.AllScenarios;
        string? framework = null;
        string? scenario = null;

        for (var i = 1; i < args.Length - 1; i += 2)
        {
            var value = args[i + 1];
            switch (args[i].ToLowerInvariant())
            {
                case "--media-dir":
                    mediaDir = value;
                    break;
                case "--artifacts":
                    artifactsDir = value;
                    break;
                case "--large-bytes":
                    largeBytes = long.Parse(value);
                    break;
                case "--frameworks":
                    frameworks = Frameworks.ParseList(value);
                    break;
                case "--scenarios":
                    scenarios = value
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(s => s.ToUpperInvariant())
                        .ToList();
                    break;
                case "--framework":
                    framework = value.ToUpperInvariant();
                    break;
                case "--scenario":
                    scenario = value.ToUpperInvariant();
                    break;
                default:
                    return null;
            }
        }

        return command switch
        {
            "prep" when mediaDir is not null => new CliOptions(command, mediaDir, null, largeBytes, frameworks, scenarios, null, null),
            "matrix" when mediaDir is not null && artifactsDir is not null => new CliOptions(command, mediaDir, artifactsDir, largeBytes, frameworks, scenarios, null, null),
            "run" when mediaDir is not null && artifactsDir is not null && framework is not null && scenario is not null => new CliOptions(command, mediaDir, artifactsDir, largeBytes, frameworks, scenarios, framework, scenario),
            "report" when artifactsDir is not null => new CliOptions(command, null, artifactsDir, largeBytes, frameworks, scenarios, null, null),
            _ => null,
        };
    }
}
