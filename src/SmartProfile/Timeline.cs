using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

/// <summary>Shows where the wall time of a test run goes: idle start, few active tests, slow classes and image pulls.</summary>
static partial class Timeline
{
    private const int Steps = 20;

    private sealed record Case(string Class, string Name, double Start, double End)
    {
        internal double Seconds => End - Start;
        internal double Overlap(double from, double to) => Math.Max(0, Math.Min(to, End) - Math.Max(from, Start));
    }

    internal static object Read(string path, int top)
    {
        var run = TestRun.Load(path);
        var root = XDocument.Load(TestRun.FindFile(path)).Root!;
        var ns = root.Name.Namespace;
        var start = (DateTimeOffset)root.Element(ns + "Times")!.Attribute("start")!;
        var classes = root.Descendants(ns + "UnitTest")
            .ToDictionary(t => (string)t.Attribute("id")!, t => (string)t.Element(ns + "TestMethod")!.Attribute("className")!);
        var cases = root.Descendants(ns + "UnitTestResult")
            .Where(r => (string?)r.Attribute("outcome") != "NotExecuted")
            .Select(r => new Case(classes[(string)r.Attribute("testId")!], (string)r.Attribute("testName")!,
                Offset(r, "startTime"), Offset(r, "endTime")))
            .Where(c => c.Start >= 0)
            .ToArray();
        if (cases.Length == 0)
        {
            throw new InvalidDataException("The TRX has no executed tests.");
        }

        double Offset(XElement result, string name) =>
            ((DateTimeOffset?)result.Attribute(name) ?? throw new InvalidDataException($"A test result has no {name}."))
            .Subtract(start).TotalSeconds;

        var step = run.Elapsed / Steps;
        return new
        {
            schemaVersion = 1,
            tests = run.Summary,
            averageActiveTests = Round(cases.Sum(c => c.Seconds) / run.Elapsed),
            steps = Enumerable.Range(0, Steps).Select(i => Step(cases, i * step, (i + 1) * step)),
            imagePulls = ImagePulls(root, ns).Take(top),
            slowestClasses = cases.GroupBy(c => c.Class).OrderByDescending(g => g.Sum(c => c.Seconds)).Take(top)
                .Select(g => new { name = g.Key, tests = g.Count(), testSeconds = Round(g.Sum(c => c.Seconds)) }),
            slowestTests = cases.OrderByDescending(c => c.Seconds).Take(top)
                .Select(c => new { name = $"{c.Class}.{c.Name}", startSeconds = Round(c.Start), seconds = Round(c.Seconds) })
        };
    }

    private static object Step(Case[] cases, double from, double to) => new
    {
        fromSeconds = Round(from),
        activeTests = Round(cases.Sum(c => c.Overlap(from, to)) / (to - from)),
        started = cases.Count(c => c.Start >= from && c.Start < to),
        busiestClasses = cases.GroupBy(c => c.Class)
            .Select(g => (g.Key, Seconds: g.Sum(c => c.Overlap(from, to))))
            .Where(g => g.Seconds > 0).OrderByDescending(g => g.Seconds).Take(3).Select(g => g.Key)
    };

    // Testcontainers logs no start of a pull. The time since the previous line of the same output is the best measure.
    // An output can begin with the end of a pull. The previous line of any output then gives a lower limit.
    private static IEnumerable<object> ImagePulls(XElement root, XNamespace ns)
    {
        var outputs = root.Descendants(ns + "StdOut").Select(o => o.Value).Distinct()
            .Select(output => ContainerLog().Matches(output)
                .Select(m => (Time: TimeSpan.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture).TotalSeconds, Text: m.Groups[2].Value))
                .ToArray())
            .ToArray();
        var times = outputs.SelectMany(lines => lines.Select(l => l.Time)).ToArray();
        return outputs
            .SelectMany(lines => lines.Select((line, i) => (Image: CreatedImage().Match(line.Text).Groups[1].Value, line.Time,
                Previous: i > 0 ? lines[i - 1].Time : times.Where(t => t < line.Time).DefaultIfEmpty(0).Max())))
            .Where(p => p.Image.Length > 0)
            .GroupBy(p => (p.Image, p.Time)).Select(g => g.MaxBy(p => p.Time - p.Previous))
            .OrderByDescending(p => p.Time - p.Previous)
            .Select(p => new { image = p.Image, seconds = Round(p.Time - p.Previous) });
    }

    private static double Round(double value) => Math.Round(value, 1);

    [GeneratedRegex(@"\[testcontainers\.org (\d\d:\d\d:\d\d\.\d+)\] (.*)")]
    private static partial Regex ContainerLog();

    [GeneratedRegex(@"^Docker image (\S+) created")]
    private static partial Regex CreatedImage();
}
