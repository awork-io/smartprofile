using System.Globalization;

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
    private double unresolvedManaged;
    private double inactive;
    private double matched;
    private bool attached;
    private readonly Dictionary<string, double> namespaces = [];
    private readonly Dictionary<string, double> namespacesSelf = [];
    private readonly Dictionary<string, double> compileCallers = [];
    private double compiling;
    private readonly Dictionary<string, double> runtime = [];
    private readonly Dictionary<string, double> managed = [];

    // Marks where a stack enters the JIT compiler, so compile time stays visible without native symbols.
    private const string JitCompiler = "[JIT compiler]";

    // Almost every test stack contains these. They say nothing about the work.
    private static readonly string[] Plumbing =
        ["System.Threading", "System.Runtime.CompilerServices", "TUnit", "Microsoft.Testing"];

    private static bool IsManaged(string frame)
    {
        var separator = frame.IndexOf("::", StringComparison.Ordinal);
        return separator > 0 && frame.AsSpan(0, separator).Contains('.');
    }

    private static string? Namespace(string frame)
    {
        var type = frame[..frame.IndexOf("::", StringComparison.Ordinal)];
        var end = type.IndexOfAny(['[', '`', '+', '<']);
        var dot = (end < 0 ? type : type[..end]).LastIndexOf('.');
        var name = dot > 0 ? type[..dot] : null;
        return Plumbing.Any(p => name == p || name?.StartsWith(p + ".") == true) ? null : name;
    }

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
        if (!attached)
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
            unresolvedManaged += module == "JIT code" || module.EndsWith(".dll") ? weight : 0;
        }

        foreach (var frame in frames.Distinct())
        {
            if (!frame.StartsWith("[unknown]"))
            {
                Add(inclusive, frame, weight);
                if (IsManaged(frame) && !frame.StartsWith("System.")
                    && !frame.StartsWith("Microsoft.") && !frame.StartsWith("TUnit.") && !frame.StartsWith("Interop."))
                {
                    Add(managed, frame, weight);
                }
            }
        }

        var nearest = frames.Find(IsManaged);
        if (nearest != null && Namespace(nearest) is { } own)
        {
            Add(namespacesSelf, own, weight);
        }
        foreach (var name in frames.Where(IsManaged).Select(Namespace).OfType<string>().Distinct())
        {
            Add(namespaces, name, weight);
        }
        var compiler = frames.IndexOf(JitCompiler);
        if (compiler >= 0)
        {
            compiling += weight;
            Add(compileCallers, frames.Skip(compiler).FirstOrDefault(IsManaged) ?? "[background compilation]", weight);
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
        if (attached)
        {
            yield return "Managed thread samples exclude native work and do not measure scheduled CPU.";
        }
        if (unresolvedManaged / total > 0.1)
        {
            yield return "Over 10% of samples end in .NET code without a name. Check the perf map and methods trace in the capture directory.";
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
            source = attached ? "EventPipe managed thread samples" : "Linux perf user CPU",
            warnings = Warnings(),
            unit = "samples",
            weight = Math.Round(total, 2),
            processes,
            inactiveThreadSamples = attached ? (double?)inactive : null,
            unresolvedLeafPercent = Percent(unresolved),
            emptyStackWeight = empty,
            runtimeLeafBreakdown = Top(runtime),
            leafModules = Top(modules),
            jit = attached ? null : new { percent = Percent(compiling), causedBy = Top(compileCallers) },
            namespaces = namespaces.OrderByDescending(x => x.Value).Take(top)
                .Select(x => new { name = x.Key, inclusivePercent = Percent(x.Value),
                    selfPercent = Percent(namespacesSelf.GetValueOrDefault(x.Key)) }).ToArray(),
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

    // Resolve once during capture. Replaying a saved profile requires neither perf nor a running target.
    public void Replay(TextReader input, AttachInfo? attach)
    {
        attached = attach != null;
        inactive = attach?.InactiveSamples ?? 0;
        empty = attach?.EmptySamples ?? 0;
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
        var inCompiler = false;
        JitMap MapFor(int process)
        {
            if (!maps.TryGetValue(process, out var map))
            {
                map = new JitMap(directory, process, output != null);
                maps.Add(process, map);
            }
            return map;
        }
        void Flush()
        {
            inCompiler = false;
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
                name = MapFor(pid).Lookup(ulong.Parse(address, NumberStyles.HexNumber)) ?? name;
                image = "JIT code";
            }
            else if (image.EndsWith(".dll"))
            {
                name = MapFor(pid).LookupPrecompiled(ulong.Parse(address, NumberStyles.HexNumber)) ?? name;
            }

            var isCompiler = image == "libclrjit.so";
            if (inCompiler && !isCompiler)
            {
                stack.Add(JitCompiler);
            }
            inCompiler = isCompiler;

            if (stack.Count == 0)
            {
                module = image;
            }

            stack.Add(name == "[unknown]" ? $"[unknown] {image}" : name.Split('(')[0]);
        }

        Flush();
    }
}
