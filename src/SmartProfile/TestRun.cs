using System.Xml.Linq;

sealed class TestRun
{
    private readonly List<(string Class, string Name, string Outcome)> cases = [];
    private readonly double elapsed;
    private readonly double? startup;
    private int Passed => cases.Count(c => c.Outcome == "Passed");
    private int Skipped => cases.Count(c => c.Outcome == "NotExecuted");
    internal double Elapsed => elapsed;
    internal bool Healthy => Passed > 0 && Passed + Skipped == cases.Count;
    internal object Summary => new
    {
        passed = Passed, failed = cases.Count - Passed - Skipped, skipped = Skipped,
        elapsedSeconds = Math.Round(elapsed, 3), beforeFirstTestSeconds = startup
    };

    internal static TestRun Load(string path) => new(FindFile(path));

    internal static string FindFile(string path)
    {
        if (!Directory.Exists(path))
        {
            return path;
        }

        var files = Directory.GetFiles(path, "*.trx");
        return files.Length == 1 ? files[0] : throw new InvalidDataException("Expected one TRX per capture directory.");
    }

    private TestRun(string path)
    {
        var root = XDocument.Load(path).Root ?? throw new InvalidDataException("Empty TRX.");
        var ns = root.Name.Namespace;
        var times = root.Element(ns + "Times") ?? throw new InvalidDataException("Missing TRX times.");
        var start = (DateTimeOffset)times.Attribute("start")!;
        elapsed = ((DateTimeOffset)times.Attribute("finish")! - start).TotalSeconds;
        var classes = root.Descendants(ns + "UnitTest").ToDictionary(t => (string)t.Attribute("id")!,
            t => (string?)t.Element(ns + "TestMethod")?.Attribute("className") ?? throw new InvalidDataException("Missing test class."));
        var results = root.Descendants(ns + "UnitTestResult").ToArray();
        foreach (var r in results)
        {
            cases.Add((classes[(string)r.Attribute("testId")!], (string)r.Attribute("testName")!,
                (string)r.Attribute("outcome")!));
        }
        if (cases.Count == 0 || elapsed <= 0)
        {
            throw new InvalidDataException("Expected test results with a positive duration.");
        }
        // A test that fails in a class hook never starts, and its TRX start time is the year 1.
        var first = results.Where(r => (string?)r.Attribute("outcome") != "NotExecuted" && (DateTimeOffset?)r.Attribute("startTime") >= start)
            .Min(r => (DateTimeOffset?)r.Attribute("startTime"));
        if (first.HasValue)
        {
            startup = Math.Round((first.Value - start).TotalSeconds, 3);
        }
    }

    internal void RequireSameCases(TestRun other)
    {
        if (cases.Order().SequenceEqual(other.cases.Order()))
        {
            return;
        }

        var examples = cases.Except(other.cases).Select(c => $"only before: {c.Class}.{c.Name} {c.Outcome}").Take(3)
            .Concat(other.cases.Except(cases).Select(c => $"only after: {c.Class}.{c.Name} {c.Outcome}").Take(3));
        throw new InvalidDataException(
            $"Different classes, cases, counts or outcomes. Compare the same tests. {string.Join("; ", examples)}");
    }

    internal static object Compare(TestRun before, TestRun after)
    {
        before.RequireSameCases(after);

        return new
        {
            schemaVersion = 1, sameOutcomes = true, before = before.Summary, after = after.Summary,
            elapsedChangePercent = Math.Round(100 * (after.elapsed / before.elapsed - 1), 2)
        };
    }
}
