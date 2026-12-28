using System.Text.Json;

const string Help = """
SmartProfile — CPU profiles for .NET tests and live processes

  smartprofile run <tests.dll> --filter <TUnit pattern> --out <new directory>
  smartprofile attach <pid> --seconds <1..3600> --out <new directory>
  smartprofile report <directory> [--focus <method>]
  smartprofile measure <old tests.dll> <new tests.dll> --filter <TUnit pattern> --out <new directory>
  smartprofile timeline <run>
  smartprofile compare <baseline> <candidate>
  smartprofile doctor

Options   --pretty       Indent JSON
          --top <1..50>  Maximum rows per ranking (default 8)
          --focus <text> Show callers and work below matching methods (case-insensitive)
          --rounds <1..20>  Measured runs per build (default 3)
          --candidate-env <NAME=value>  Set a variable only for the new build
          --version      Print the tool version

Run and measure use Linux perf. Attach works on every platform. Compare and
timeline accept a capture directory or a TRX file, also one from CI. Use doctor to check dependencies.
Exit codes   0 success   1 tests failed or no pass   2 invalid input or capture
""";

var json = new JsonSerializerOptions { WriteIndented = args.Contains("--pretty") };
void Write(object result) => Console.WriteLine(JsonSerializer.Serialize(result, json));

try
{
    if (args.Length == 0 || args.Any(a => a is "--help" or "-h"))
    {
        Console.WriteLine(Help);
        return args.Length == 0 ? 2 : 0;
    }

    if (args is ["--version"])
    {
        Console.WriteLine(typeof(Profile).Assembly.GetName().Version!.ToString(3));
        return 0;
    }

    var options = new Dictionary<string, string>();
    var positional = new List<string>();
    for (var i = 1; i < args.Length; i++)
    {
        var key = args[i];
        if (key == "--pretty")
        {
            continue;
        }
        if (!key.StartsWith('-'))
        {
            positional.Add(key);
            continue;
        }
        var allowed = (args[0], key) switch
        {
            ("run", "--filter") or ("attach", "--seconds") => true,
            ("measure", "--filter" or "--rounds" or "--candidate-env") => true,
            ("run" or "attach" or "measure", "--out") => true,
            ("run" or "attach" or "report", "--focus" or "--top") or ("timeline", "--top") => true,
            _ => false
        };
        if (!allowed || ++i >= args.Length || string.IsNullOrWhiteSpace(args[i]) ||
            args[i].StartsWith("--") || !options.TryAdd(key, args[i]))
        {
            throw new ArgumentException($"Unknown, duplicate or incomplete option {key}. See smartprofile --help.");
        }
    }

    string Require(string key) => options.TryGetValue(key, out var value)
        ? value : throw new ArgumentException($"Missing {key}. See smartprofile --help.");
    var top = int.Parse(options.GetValueOrDefault("--top", "8"));
    if (top is < 1 or > 50)
    {
        throw new ArgumentException("--top must be between 1 and 50.");
    }

    var exit = 0;
    string directory;
    switch (args[0], positional)
    {
        case ("doctor", []):
            Write(Capture.Doctor());
            return 0;
        case ("compare", [var baseline, var candidate]):
            var before = TestRun.Load(baseline);
            var after = TestRun.Load(candidate);
            Write(TestRun.Compare(before, after));
            return before.Healthy && after.Healthy ? 0 : 1;
        case ("timeline", [var run]):
            Write(Timeline.Read(run, top));
            return 0;
        case ("measure", [var oldDll, var newDll]):
            var rounds = int.Parse(options.GetValueOrDefault("--rounds", "3"));
            var variable = options.GetValueOrDefault("--candidate-env");
            if (rounds is < 1 or > 20 || variable?.IndexOf('=') is <= 0)
            {
                throw new ArgumentException("--rounds must be between 1 and 20, and --candidate-env needs NAME=value.");
            }
            var measurement = new Measurement(TestDll(oldDll), TestDll(newDll), Require("--filter"), variable);
            var (healthy, measured) = await measurement.Run(rounds, CreateDirectory(Require("--out")));
            Write(measured);
            return healthy ? 0 : 1;
        case ("run", [var dll]):
            var filter = Require("--filter");
            var testDll = TestDll(dll);
            directory = CreateDirectory(Require("--out"));
            exit = await Capture.Run(testDll, filter, directory);
            break;
        case ("attach", [var process]) when int.TryParse(process, out var pid) && pid > 0:
            var seconds = int.Parse(Require("--seconds"));
            if (seconds is < 1 or > 3600)
            {
                throw new ArgumentException("--seconds must be between 1 and 3600.");
            }
            directory = CreateDirectory(Require("--out"));
            await RuntimeTrace.Attach(pid, seconds, directory);
            break;
        case ("report", [var path]):
            directory = Path.GetFullPath(path);
            break;
        default:
            throw new ArgumentException("Invalid command or arguments. See smartprofile --help.");
    }

    var report = new Profile(options.GetValueOrDefault("--focus"), top);
    await Capture.ReadStacks(directory, report, args[0] == "run");

    var tests = Directory.GetFiles(directory, "*.trx").Select(TestRun.Load).ToArray();
    Write(new { schemaVersion = 1, directory, tests = tests.Select(t => t.Summary), profile = report.Summary() });
    return exit != 0 || tests.Any(t => !t.Healthy) ? 1 : 0;
}
catch (Exception error) when (error is IOException or InvalidDataException or System.ComponentModel.Win32Exception
    or JsonException or UnauthorizedAccessException or System.Xml.XmlException or FormatException or TimeoutException
    or Microsoft.Diagnostics.NETCore.Client.DiagnosticsClientException or ArgumentException or OverflowException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
{
    var code = error switch
    {
        ArgumentException => "invalid_arguments",
        System.ComponentModel.Win32Exception => "collector_unavailable",
        UnauthorizedAccessException => "access_denied",
        TimeoutException => "timeout",
        _ => "invalid_capture"
    };
    Write(new { schemaVersion = 1, error = new { code, message = error.Message } });
    return 2;
}

static string TestDll(string path)
{
    return File.Exists(path) && path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
        ? Path.GetFullPath(path)
        : throw new ArgumentException($"Supply an existing built TUnit test DLL. Not found at {path}");
}

static string CreateDirectory(string output)
{
    var path = Path.GetFullPath(output);
    if (Path.Exists(path))
    {
        throw new ArgumentException($"Choose a new capture directory. Already exists at {path}");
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
