using System.Globalization;
using System.Text.Json;

sealed class Profile(string? focus, int top)
{
    private readonly Dictionary<string, double> self = [];
    private readonly Dictionary<string, double> inclusive = [];
    private readonly Dictionary<string, double> paths = [];
    private readonly Dictionary<string, double> modules = [];
    private readonly Dictionary<int, int> processes = [];
    private readonly Dictionary<string, double> branches = [];
    private readonly Dictionary<string, double> descendants = [];
    private readonly Dictionary<string, double> leaves = [];
    private double empty;
    private double total;
    private double unresolved;
    private double inactive;
    private double matched;
    private bool sharp;
    private readonly Dictionary<string, double> runtime = [];
    private readonly Dictionary<string, double> managed = [];

    private static void Add(Dictionary<string, double> counts, string key, double weight)
    {
        counts[key] = counts.GetValueOrDefault(key) + weight;
    }

    private void Sample(List<string> frames, string module, double weight)
    {
        if (frames.Count == 0)
        {
            return;
        }

        total += weight;
        Add(modules, module, weight);
        Add(self, frames[0], weight);
        if (!sharp)
        {
            var category = module switch
            {
                "libclrjit.so" => "JIT compiler",
                "libcoreclr.so" when frames[0].Contains("gc_heap::") || frames[0].Contains("GCHeap::") => "GC heap",
                "libcoreclr.so" when frames[0].StartsWith("JIT_") && frames[0].Contains("Profile") => "Profile helpers",
                "libcoreclr.so" => "Other runtime",
                _ => "Other modules"
            };
            Add(runtime, category, weight);
        }
        if (frames[0].StartsWith("[unknown]"))
        {
            unresolved += weight;
        }

        foreach (var frame in frames.Distinct())
        {
            if (!frame.StartsWith("[unknown]"))
            {
                Add(inclusive, frame, weight);
                if ((sharp || frame.Contains("::")) && frame.Contains('.') && !frame.StartsWith("System.")
                    && !frame.StartsWith("Microsoft.") && !frame.StartsWith("TUnit.") && !frame.StartsWith("Interop."))
                {
                    Add(managed, frame, weight);
                }
            }
        }

        if (!string.IsNullOrEmpty(focus))
        {
            var index = frames.FindIndex(f => f.Contains(focus, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                matched += weight;
                Add(leaves, frames[0], weight);
                // Attribute each sample to the outermost match, even for recursive calls.
                var outer = frames.FindLastIndex(f => f.Contains(focus, StringComparison.OrdinalIgnoreCase));
                Add(branches, outer == 0 ? "[self]" : frames[outer - 1], weight);
                foreach (var child in frames.Take(outer).Distinct())
                {
                    Add(descendants, child, weight);
                }
                Add(paths, string.Join(" <- ", frames.Skip(index).Take(4)), weight);
            }
        }
    }

    private IEnumerable<string> Warnings()
    {
        if (sharp)
        {
            yield return "Managed thread samples exclude native work and do not measure scheduled CPU.";
        }
        if (unresolved / total > 0.1)
        {
            yield return "Over 10% of leaf samples lack symbols. Check JIT maps and native debug files.";
        }
        if (focus != null && matched == 0)
        {
            yield return "No frame matched the focus. Try a shorter method name.";
        }
    }

    public object Summary()
    {
        if (total == 0)
        {
            throw new InvalidDataException("No usable samples. Check permissions, capture length and target activity.");
        }

        double Percent(double n) => Math.Round(100 * n / total, 2);
        object Top(Dictionary<string, double> source) => source.OrderByDescending(x => x.Value).Take(top)
            .Select(x => new { name = x.Key, percent = Percent(x.Value) }).ToArray();

        object Within(Dictionary<string, double> source) => source.OrderByDescending(x => x.Value).Take(top)
            .Select(x => new { name = x.Key, percentOfFocus = Math.Round(100 * x.Value / matched, 2),
                percentOfTotal = Percent(x.Value) }).ToArray();

        return new
        {
            source = sharp ? "SharpLsp managed thread time" : "Linux perf user CPU",
            warnings = Warnings(),
            unit = sharp ? "active managed thread ms" : "samples",
            weight = Math.Round(total, 2),
            processes,
            inactiveThreadMs = sharp ? (double?)Math.Round(inactive, 2) : null,
            unresolvedLeafPercent = Percent(unresolved),
            emptyStackWeight = empty,
            runtimeLeafBreakdown = Top(runtime),
            leafModules = Top(modules),
            hottestSelf = Top(self),
            hottestInclusive = Top(inclusive),
            nonFrameworkInclusive = Top(managed),
            focus,
            matchedPercent = Percent(matched),
            callers = Top(paths),
            subtree = matched == 0 ? null : new
            {
                weight = Math.Round(matched, 2),
                children = Within(branches),
                inclusive = Within(descendants),
                self = Within(leaves)
            }
        };
    }

    public void ReadSharp(string path)
    {
        sharp = true;
        var frames = new List<(string name, string module)>();
        var stopped = false;
        long ticks = 0;
        var target = 0;
        foreach (var line in File.ReadLines(path))
        {
            using var json = JsonDocument.Parse(line);
            var message = json.RootElement;
            switch (message.GetProperty("kind").GetString())
            {
                case "attached":
                    target = message.GetProperty("pid").GetInt32();
                    processes.Add(target, 0);
                    break;
                case "frames":
                    foreach (var frame in message.GetProperty("items").EnumerateArray())
                    {
                        var name = (frame.GetProperty("name").GetString() ?? "[unknown]").Split('(')[0];
                        if (frame.TryGetProperty("file", out var file) && file.GetString() != null)
                        {
                            name += $" ({Path.GetFileName(file.GetString())}:{(frame.TryGetProperty("line", out var number) ? number.ToString() : "?")})";
                        }
                        frames.Add((name, frame.TryGetProperty("module", out var module) ? module.GetString() ?? "?" : "?"));
                    }
                    break;
                case "ticks":
                    foreach (var tick in message.GetProperty("items").EnumerateArray())
                    {
                        ticks++;
                        var weight = tick.GetProperty("weight_ms").GetDouble();
                        if (weight <= 0 || !double.IsFinite(weight))
                        {
                            throw new InvalidDataException("Expected a positive tick weight.");
                        }
                        foreach (var thread in tick.GetProperty("threads").EnumerateArray())
                        {
                            if (!thread.GetProperty("active").GetBoolean())
                            {
                                inactive += weight;
                                continue;
                            }

                            var stack = thread.GetProperty("stack").EnumerateArray().Select(i => frames[i.GetInt32()]).ToList();
                            if (stack.Count == 0)
                            {
                                empty += weight;
                            }
                            else
                            {
                                processes[target]++;
                                Sample(stack.Select(x => x.name).ToList(), stack[0].module, weight);
                            }
                        }
                    }
                    break;
                case "stopped":
                    stopped = message.GetProperty("tick_count").GetInt64() == ticks;
                    break;
                case "failure":
                    throw new InvalidDataException(line);
            }
        }

        if (!stopped)
        {
            throw new InvalidDataException("Incomplete SharpLsp capture.");
        }
    }

    // Resolve once during capture. Replaying a saved profile requires neither perf nor a running target.
    public void Replay(StreamReader input)
    {
        while (input.ReadLine() is { } line)
        {
            var fields = line.Split('\t');
            if (fields.Length < 3)
            {
                throw new InvalidDataException("Malformed stack row.");
            }
            var pid = int.Parse(fields[0]);
            processes[pid] = processes.GetValueOrDefault(pid) + 1;
            Sample(fields.Skip(2).ToList(), fields[1], 1);
        }
    }

    public void ReadPerfStacks(TextReader input, string directory, StreamWriter? output)
    {
        var maps = new Dictionary<int, JitMap>();
        var stack = new List<string>();
        var module = "unknown";
        var pid = 0;
        void Flush()
        {
            if (stack.Count > 0)
            {
                processes[pid] = processes.GetValueOrDefault(pid) + 1;
                output?.WriteLine($"{pid}\t{module}\t{string.Join('\t', stack)}");
                Sample(stack, module, 1);
                stack.Clear();
            }
        }

        while (input.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                Flush();
                module = "unknown";
                continue;
            }

            line = line.Trim();
            if (line.EndsWith("cpu-clock:u:"))
            {
                Flush();
                pid = int.Parse(line.AsSpan(0, line.IndexOf(' ')));
                continue;
            }

            var location = line.LastIndexOf(" (/", StringComparison.Ordinal);
            if (location < 0)
            {
                stack.Add("[unknown]");
                continue;
            }

            if (pid <= 0)
            {
                throw new InvalidDataException("Expected perf cpu-clock:u events with process IDs.");
            }
            var address = line.AsSpan(0, line.IndexOf(' '));
            var image = Path.GetFileName(line[(location + 2)..^1]);
            var name = line[(address.Length + 1)..location].Trim();
            if (image.StartsWith("memfd:doublemapper") || image.StartsWith("perf-"))
            {
                if (!maps.TryGetValue(pid, out var map))
                {
                    map = new JitMap(directory, pid, output != null);
                    maps.Add(pid, map);
                }

                name = map.Lookup(ulong.Parse(address, NumberStyles.HexNumber)) ?? name;
                image = "JIT code";
            }

            if (stack.Count == 0)
            {
                module = image;
            }

            stack.Add(name == "[unknown]" ? $"[unknown] {image}" : name.Split('(')[0]);
        }

        Flush();
    }
}
