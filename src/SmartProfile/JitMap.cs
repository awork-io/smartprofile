// Linux maps .NET's writable JIT region as a deleted memfd. Resolve the sampled
// virtual address in that process's perf map, never another test host's map.
sealed class JitMap
{
    // Precompiled methods are reported by start address only. Larger gaps belong to unknown code.
    private const ulong MaxPrecompiledMethodSize = 64 * 1024;

    private readonly (ulong[] starts, string[] names) precompiled;
    private readonly ulong[] starts;
    private readonly (ulong end, string name)[] entries;

    public JitMap(string directory, int pid, bool capture)
    {
        var file = $"perf-{pid}.map";
        var saved = Path.Combine(directory, file);
        var source = Path.Combine("/tmp", file);
        if (capture && File.Exists(source) && new FileInfo(source).LinkTarget == null)
        {
            File.Copy(source, saved);
        }

        var symbols = new SortedDictionary<ulong, (ulong, string)>();
        if (File.Exists(saved))
        {
            foreach (var line in File.ReadLines(saved))
            {
                var fields = line.Split(' ', 3);
                if (fields.Length != 3 || !fields[0].StartsWith("0x"))
                {
                    continue;
                }

                var start = Convert.ToUInt64(fields[0], 16);
                var name = fields[2].Split('(')[0];
                var method = name.IndexOf("::", StringComparison.Ordinal);
                if (method >= 0)
                {
                    name = name[(name.LastIndexOf(' ', method) + 1)..];
                }
                symbols[start] = (start + Convert.ToUInt64(fields[1], 16), name);
            }
        }

        precompiled = RuntimeTrace.ReadPrecompiledMethods(Path.Combine(directory, $"methods-{pid}.nettrace"));
        starts = symbols.Keys.ToArray();
        entries = symbols.Values.ToArray();
    }

    public string? Lookup(ulong address)
    {
        var index = Array.BinarySearch(starts, address);
        if (index < 0)
        {
            index = ~index - 1;
        }
        return index >= 0 && address < entries[index].end ? entries[index].name : null;
    }

    public string? LookupPrecompiled(ulong address)
    {
        var index = Array.BinarySearch(precompiled.starts, address);
        if (index < 0)
        {
            index = ~index - 1;
        }
        return index >= 0 && address - precompiled.starts[index] < MaxPrecompiledMethodSize ? precompiled.names[index] : null;
    }
}
