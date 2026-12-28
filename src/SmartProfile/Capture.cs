using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;

static class Capture
{
    internal static string Perf => Environment.GetEnvironmentVariable("PERF") ?? "perf";

    internal static object Doctor()
    {
        static string? Locate(string tool)
        {
            var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
            return File.Exists(tool) ? tool : dirs.Select(dir => Path.Combine(dir, tool)).FirstOrDefault(File.Exists);
        }
        return new
        {
            schemaVersion = 1,
            runtime = Environment.Version.ToString(),
            linux = OperatingSystem.IsLinux(),
            perf = Locate(Perf),
            instructionCounter = OperatingSystem.IsLinux() && Locate(Perf) != null && Measurement.CountsInstructions(Perf),
            symbolRoot = Environment.GetEnvironmentVariable("PERF_SYMFS")
        };
    }

    private static void CheckSymbolRoot()
    {
        if (Environment.GetEnvironmentVariable("PERF_SYMFS") is { Length: > 0 } root && !Directory.Exists(root))
        {
            throw new ArgumentException($"PERF_SYMFS is not a directory. Found {root}");
        }
    }

    private static Process Start(string tool, params string[] arguments)
    {
        var info = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardInput = true };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        return Process.Start(info) ?? throw new IOException($"Could not start {tool}");
    }

    // Recording from exec includes discovery and the out-of-process Microsoft.Testing.Platform host.
    public static async Task<int> Run(string dll, string filter, string directory)
    {
        var file = Path.Combine(directory, "perf.data");
        if (!OperatingSystem.IsLinux())
        {
            throw new ArgumentException("run requires Linux perf. Use attach for a running .NET process.");
        }
        CheckSymbolRoot();
        using var child = Start(Perf, ["record", "-o", file, "-e", "cpu-clock:u", "-F", "199", "--call-graph", "fp",
            "--", "env", .. RuntimeTrace.EnvironmentFor(directory), "DOTNET_PerfMapEnabled=3", "dotnet", dll, "--treenode-filter", filter, "--report-trx",
            "--results-directory", directory]);
        await using var log = File.Create(Path.Combine(directory, "tests.log"));
        await child.StandardOutput.BaseStream.CopyToAsync(log);
        await child.WaitForExitAsync();
        if (!Directory.EnumerateFiles(directory, "*.trx").Any())
        {
            throw new InvalidDataException($"No TRX produced (exit {child.ExitCode}). Inspect {log.Name}");
        }

        return child.ExitCode;
    }

    public static async Task ReadStacks(string directory, Profile report, bool capture)
    {
        var archive = Path.Combine(directory, RuntimeTrace.StackArchive);
        var attach = Path.Combine(directory, RuntimeTrace.AttachFile);
        if (!capture && File.Exists(archive))
        {
            using var reader = new StreamReader(new GZipStream(File.OpenRead(archive), CompressionMode.Decompress));
            report.Replay(reader, File.Exists(attach) ? JsonSerializer.Deserialize<AttachInfo>(await File.ReadAllTextAsync(attach)) : null);
            return;
        }

        var data = Path.Combine(directory, "perf.data");
        if (!File.Exists(data))
        {
            throw new InvalidDataException("Expected stacks.tsv.gz or perf.data.");
        }

        List<string> options = ["script", "-i", data, "-F", "pid,time,event,ip,sym,dso"];
        if (Environment.GetEnvironmentVariable("PERF_SYMFS") is { Length: > 0 } symbols)
        {
            options.AddRange(["--symfs", symbols]);
        }

        using var child = Start(Perf, options.ToArray());
        try
        {
            using (var output = capture
                ? new StreamWriter(new GZipStream(File.Create(archive + ".partial"), CompressionLevel.Fastest))
                : null)
            {
                report.ReadPerfStacks(child.StandardOutput, directory, output);
            }
            await child.WaitForExitAsync();
            if (child.ExitCode != 0)
            {
                throw new InvalidDataException($"perf script exited with {child.ExitCode}");
            }
            if (capture)
            {
                File.Move(archive + ".partial", archive);
            }
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill();
            }
        }
    }
}
