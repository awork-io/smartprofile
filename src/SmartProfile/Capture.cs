using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;

static class Capture
{
    private static string Perf => Environment.GetEnvironmentVariable("PERF") ?? "perf";

    internal static object Doctor()
    {
        static string? Locate(string tool)
        {
            var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
            return dirs.Select(dir => Path.Combine(dir, tool)).FirstOrDefault(File.Exists);
        }
        return new
        {
            schemaVersion = 1,
            runtime = Environment.Version.ToString(),
            linux = OperatingSystem.IsLinux(),
            perf = Locate(Perf),
            sharpLsp = Locate(Environment.GetEnvironmentVariable("SHARPLSP_ENGINE") ?? "lsp-profiler-dotnet-engine"),
            symbolRoot = Environment.GetEnvironmentVariable("PERF_SYMFS")
        };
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
        using var child = Start(Perf, "record", "-o", file, "-e", "cpu-clock:u", "-F", "199", "--call-graph", "fp",
            "--", "env", "DOTNET_PerfMapEnabled=3", "dotnet", dll, "--treenode-filter", filter, "--report-trx",
            "--results-directory", directory);
        await using var log = File.Create(Path.Combine(directory, "tests.log"));
        await child.StandardOutput.BaseStream.CopyToAsync(log);
        await child.WaitForExitAsync();
        if (!Directory.EnumerateFiles(directory, "*.trx").Any())
        {
            throw new InvalidDataException($"No TRX produced (exit {child.ExitCode}). Inspect {log.Name}");
        }

        return child.ExitCode;
    }

    public static async Task ReadPerf(string directory, Profile report, bool capture)
    {
        var archive = Path.Combine(directory, "stacks.tsv.gz");
        if (!capture && File.Exists(archive))
        {
            using var reader = new StreamReader(new GZipStream(File.OpenRead(archive), CompressionMode.Decompress));
            report.Replay(reader);
            return;
        }

        var data = Path.Combine(directory, "perf.data");
        if (!File.Exists(data))
        {
            throw new InvalidDataException("Expected perf.data or sharp.ndjson.");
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

    public static async Task Attach(int pid, int seconds, string directory)
    {
        var engine = Environment.GetEnvironmentVariable("SHARPLSP_ENGINE") ?? "lsp-profiler-dotnet-engine";
        using var child = Start(engine, "cpu", "--pid", pid.ToString());
        try
        {
            await using var log = File.CreateText(Path.Combine(directory, "sharp.ndjson"));
            var first = await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15));
            using var handshake = JsonDocument.Parse(first ?? throw new InvalidDataException("SharpLsp exited before attaching."));
            if (handshake.RootElement.GetProperty("kind").GetString() != "attached")
            {
                throw new InvalidDataException(first);
            }

            await log.WriteLineAsync(first);
            await log.FlushAsync();
            var copy = CopyLines(child.StandardOutput, log);
            var done = child.WaitForExitAsync();
            if (await Task.WhenAny(done, Task.Delay(TimeSpan.FromSeconds(seconds))) != done && !child.HasExited)
            {
                await child.StandardInput.WriteLineAsync("stop");
            }

            await Task.WhenAll(copy, done).WaitAsync(TimeSpan.FromSeconds(60));
            if (child.ExitCode != 0)
            {
                throw new InvalidDataException($"SharpLsp exited with {child.ExitCode}. Inspect {directory}/sharp.ndjson");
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

    private static async Task CopyLines(StreamReader input, StreamWriter output)
    {
        while (await input.ReadLineAsync() is { } line)
        {
            await output.WriteLineAsync(line);
        }
    }
}
