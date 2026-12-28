using System.Diagnostics.Tracing;
using System.IO.Compression;
using System.Text.Json;
using Microsoft.Diagnostics.NETCore.Client;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.Diagnostics.Tracing.EventPipe;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Clr;

// Reads what only the .NET runtime knows. That is where precompiled methods start, and the managed stacks of a live process.
static class RuntimeTrace
{
    internal const string StackArchive = "stacks.tsv.gz";
    internal const string AttachFile = "attach.json";

    private const string RuntimeProvider = "Microsoft-Windows-DotNETRuntime";
    private const long CompilationDiagnosticKeyword = 0x2000000000;

    // perf maps contain only JIT-compiled methods. The runtime reports each precompiled framework method on first use.
    public static string[] EnvironmentFor(string directory) =>
    [
        "DOTNET_EnableEventPipe=1",
        "DOTNET_EventPipeOutputStreaming=1",
        "DOTNET_EventPipeRundown=0",
        $"DOTNET_EventPipeOutputPath={Path.Combine(directory, "methods-{pid}.nettrace")}",
        $"DOTNET_EventPipeConfig={RuntimeProvider}:0x{CompilationDiagnosticKeyword:x}:5"
    ];

    public static (ulong[] Starts, string[] Names) ReadPrecompiledMethods(string file)
    {
        var methods = new SortedDictionary<ulong, string>();
        if (File.Exists(file))
        {
            using var source = new EventPipeEventSource(file);
            source.Clr.MethodR2RGetEntryPoint += e => methods[(ulong)e.EntryPoint] = $"{e.MethodNamespace}::{e.MethodName}";
            source.Process();
        }
        return (methods.Keys.ToArray(), methods.Values.ToArray());
    }

    public static async Task Attach(int pid, int seconds, string directory)
    {
        var trace = Path.Combine(directory, "attach.nettrace");
        EventPipeProvider[] providers =
        [
            new("Microsoft-DotNETCore-SampleProfiler", EventLevel.Informational),
            new(RuntimeProvider, EventLevel.Informational, (long)ClrTraceEventParser.Keywords.Default)
        ];
        using (var session = await new DiagnosticsClient(pid).StartEventPipeSessionAsync(providers, requestRundown: true, 256, default))
        {
            await using var file = File.Create(trace);
            var copy = session.EventStream.CopyToAsync(file);
            if (await Task.WhenAny(copy, Task.Delay(TimeSpan.FromSeconds(seconds))) != copy)
            {
                await session.StopAsync(default).WaitAsync(TimeSpan.FromSeconds(60));
            }
            await copy.WaitAsync(TimeSpan.FromSeconds(60));
        }

        await SaveStacks(pid, trace, directory);
    }

    private static async Task SaveStacks(int pid, string trace, string directory)
    {
        long inactive = 0;
        long empty = 0;
        var index = TraceLog.CreateFromEventPipeDataFile(trace);
        using (var log = new TraceLog(index))
        await using (var output = new StreamWriter(new GZipStream(
            File.Create(Path.Combine(directory, StackArchive)), CompressionLevel.Fastest)))
        {
            foreach (var traceEvent in log.Events)
            {
                if (traceEvent is not ClrThreadSampleTraceData sample)
                {
                    continue;
                }

                if (sample.Type != ClrThreadSampleType.Managed)
                {
                    inactive++;
                    continue;
                }

                var frames = new List<string>();
                var module = "unknown";
                for (var stack = sample.CallStack(); stack != null; stack = stack.Caller)
                {
                    if (frames.Count == 0)
                    {
                        module = stack.CodeAddress.ModuleName;
                    }
                    frames.Add(FrameName(stack.CodeAddress));
                }

                if (frames.Count == 0)
                {
                    empty++;
                }
                else
                {
                    await output.WriteLineAsync($"{pid}\t{module}\t{string.Join('\t', frames)}");
                }
            }
        }

        File.Delete(index);
        await File.WriteAllTextAsync(Path.Combine(directory, AttachFile), JsonSerializer.Serialize(new AttachInfo(inactive, empty)));
    }

    private static string FrameName(TraceCodeAddress address)
    {
        var name = address.FullMethodName.Split('(')[0];
        if (name.Length == 0)
        {
            return $"[unknown] {address.ModuleName}";
        }

        // Separate type and method like perf maps do. Dots inside generic arguments do not count.
        var depth = 0;
        for (var i = name.Length - 1; i > 0; i--)
        {
            depth += name[i] switch { ']' or '>' => 1, '[' or '<' => -1, _ => 0 };
            if (depth == 0 && name[i] == '.')
            {
                var end = name[i - 1] == '.' ? i - 1 : i;
                return $"{name[..end]}::{name[(end + 1)..]}";
            }
        }
        return name;
    }
}
