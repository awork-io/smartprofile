using System.Text.Json;
using System.Xml.Linq;

const string help = """
SmartProfile • .NET profiling for agents
  smartprofile run TESTS.dll TUNIT_FILTER NEW_DIRECTORY
  smartprofile attach PID SECONDS NEW_DIRECTORY
  smartprofile report DIRECTORY [FRAME_SUBSTRING]

run follows the TUnit process tree on Linux (PERF or perf on PATH).
attach uses SHARPLSP_ENGINE or lsp-profiler-dotnet-engine on PATH.
Output is JSON. Raw artifacts stay in the specified directory.
""";

try
{
    var exit = 0;
    string directory;
    string? focus = null;
    switch (args)
    {
        case ["run", var dll, var filter, var output] when File.Exists(dll) && filter.Length > 0:
            directory = CreateDirectory(output);
            exit = await Capture.Run(Path.GetFullPath(dll), filter, directory);
            break;
        case ["attach", var process, var length, var output] when int.TryParse(process, out var pid) && pid > 0
            && int.TryParse(length, out var seconds) && seconds is >= 1 and <= 3600:
            directory = CreateDirectory(output);
            await Capture.Attach(pid, seconds, directory);
            break;
        case ["report", var path, ..] when args.Length <= 3:
            directory = Path.GetFullPath(path);
            focus = args.ElementAtOrDefault(2);
            break;
        default:
            Console.Error.WriteLine(help);
            return args is ["--help"] or ["-h"] ? 0 : 2;
    }

    var report = new Profile(focus);
    var trace = Path.Combine(directory, "sharp.ndjson");
    if (File.Exists(trace))
    {
        report.ReadSharp(trace);
    }
    else
    {
        await Capture.ReadPerf(directory, report, args[0] == "run");
    }

    var tests = Directory.GetFiles(directory, "*.trx").Select(Results).ToArray();
    Console.WriteLine(JsonSerializer.Serialize(new { directory, tests, profile = report.Summary() }));
    if (exit != 0)
    {
        return exit;
    }

    return tests.Any(x => x.failed > 0 || x.passed == 0) ? 1 : 0;
}
catch (Exception error) when (error is IOException or InvalidDataException or System.ComponentModel.Win32Exception
    or JsonException or UnauthorizedAccessException or System.Xml.XmlException or FormatException or TimeoutException)
{
    Console.Error.WriteLine(JsonSerializer.Serialize(new { error = error.Message }));
    return 2;
}

static string CreateDirectory(string output)
{
    var path = Path.GetFullPath(output);
    if (Directory.Exists(path))
    {
        throw new IOException($"Choose a new capture directory. Already exists at {path}");
    }

    if (OperatingSystem.IsWindows())
    {
        Directory.CreateDirectory(path);
    }
    else
    {
        Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    return path;
}

static TestSummary Results(string path)
{
    var root = XDocument.Load(path).Root ?? throw new InvalidDataException("Empty TRX.");
    var ns = root.Name.Namespace;
    var times = root.Element(ns + "Times") ?? throw new InvalidDataException("Missing TRX times.");
    var start = (DateTimeOffset)times.Attribute("start")!;
    var results = root.Descendants(ns + "UnitTestResult").ToArray();
    int Count(string value) => results.Count(r => (string?)r.Attribute("outcome") == value);
    var first = results.Where(r => (string?)r.Attribute("outcome") != "NotExecuted")
        .Min(r => (DateTimeOffset?)r.Attribute("startTime"));
    return new TestSummary(Count("Passed"), results.Length - Count("Passed") - Count("NotExecuted"), Count("NotExecuted"),
        Math.Round(((DateTimeOffset)times.Attribute("finish")! - start).TotalSeconds, 3), (first - start)?.TotalSeconds);
}

sealed record TestSummary(int passed, int failed, int skipped, double elapsedSeconds, double? beforeFirstTestSeconds);
