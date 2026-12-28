using System.Diagnostics;
using System.Globalization;

// Runs two builds side by side without a profiler. Both share the machine load, so only the difference between them remains.
sealed class Measurement(string oldDll, string newDll, string filter, string? candidateVariable)
{
    private const string Instructions = "instructions:u";
    private const string CpuTime = "cpu-clock:u";

    private sealed record Sample(TestRun Tests, int ExitCode, double? Instructions, double CpuSeconds);

    public async Task<(bool Healthy, object Result)> Run(int rounds, string directory)
    {
        var before = new List<Sample>();
        var after = new List<Sample>();
        for (var round = 1; round <= rounds; round++)
        {
            var pair = await Task.WhenAll(
                RunOnce(oldDll, null, Path.Combine(directory, $"before-{round}")),
                RunOnce(newDll, candidateVariable, Path.Combine(directory, $"after-{round}")));
            before.Add(pair[0]);
            after.Add(pair[1]);
            before[0].Tests.RequireSameCases(pair[0].Tests);
            before[0].Tests.RequireSameCases(pair[1].Tests);
        }

        var all = before.Concat(after).ToArray();
        return (all.All(sample => sample.Tests.Healthy && sample.ExitCode == 0), new
        {
            schemaVersion = 1,
            directory,
            rounds,
            tests = before[0].Tests.Summary,
            instructions = all.Any(sample => sample.Instructions is null)
                ? null
                : Change(before.Select(s => s.Instructions!.Value), after.Select(s => s.Instructions!.Value)),
            cpuSeconds = Change(before.Select(s => s.CpuSeconds), after.Select(s => s.CpuSeconds)),
            elapsedSeconds = Change(before.Select(s => s.Tests.Elapsed), after.Select(s => s.Tests.Elapsed))
        });
    }

    public static bool CountsInstructions(string perf)
    {
        var info = new ProcessStartInfo(perf, ["stat", "-x,", "-e", Instructions, "--", "true"]) { RedirectStandardError = true };
        using var child = Process.Start(info)!;
        return Parse(child.StandardError.ReadToEnd().Split('\n'), Instructions) is not null;
    }

    private async Task<Sample> RunOnce(string dll, string? variable, string directory)
    {
        Directory.CreateDirectory(directory);
        var counters = Path.Combine(directory, "counters.csv");
        var info = new ProcessStartInfo(Capture.Perf,
        [
            "stat", "-x,", "-e", $"{Instructions},{CpuTime}", "-o", counters, "--", "dotnet", dll, "--treenode-filter", filter,
            "--report-trx", "--results-directory", directory
        ])
        { RedirectStandardOutput = true };
        if (variable?.Split('=', 2) is [var name, var value])
        {
            info.Environment[name] = value;
        }

        using var child = Process.Start(info) ?? throw new IOException($"Could not start {Capture.Perf}");
        await using var log = File.Create(Path.Combine(directory, "tests.log"));
        await child.StandardOutput.BaseStream.CopyToAsync(log);
        await child.WaitForExitAsync();
        if (Directory.GetFiles(directory, "*.trx").Length == 0)
        {
            throw new InvalidDataException($"No TRX produced (exit {child.ExitCode}). Inspect {log.Name}");
        }

        var lines = await File.ReadAllLinesAsync(counters);
        var milliseconds = Parse(lines, CpuTime) ?? throw new InvalidDataException($"No CPU time in {counters}");
        return new Sample(TestRun.Load(directory), child.ExitCode, Parse(lines, Instructions), milliseconds / 1000);
    }

    // A virtual machine without hardware counters reports <not supported> in place of the number.
    private static double? Parse(IEnumerable<string> lines, string counter)
    {
        var fields = lines.Select(line => line.Split(',')).FirstOrDefault(f => f.Length > 2 && f[2] == counter);
        return double.TryParse(fields?[0], CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    private static object Change(IEnumerable<double> before, IEnumerable<double> after)
    {
        var (old, current) = (before.Order().ToArray(), after.Order().ToArray());
        var change = 100 * (Median(current) / Median(old) - 1);
        var noise = 100 * Math.Max(Spread(old), Spread(current));
        return new
        {
            before = Round(Median(old)),
            after = Round(Median(current)),
            changePercent = Math.Round(change, 2),
            noisePercent = old.Length > 1 ? (double?)Math.Round(noise, 2) : null,
            // One round shows a difference but cannot show whether it repeats.
            aboveNoise = old.Length > 1 ? (bool?)(Math.Abs(change) > noise) : null
        };
    }

    private static double Median(double[] sorted) => (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;

    private static double Spread(double[] sorted) => (sorted[^1] - sorted[0]) / Median(sorted);

    private static double Round(double value) => value > 1000 ? Math.Round(value) : Math.Round(value, 3);
}
