# CLI contract · v1

Commands use case-sensitive option names. Quote the filter so the shell cannot expand the asterisks. Capture directories must be new.

```
smartprofile run <tests.dll> --filter <pattern> --out <directory>
smartprofile attach <pid> --seconds <1..3600> --out <directory>
smartprofile report <directory>
smartprofile compare <before> <after>
smartprofile doctor
```

Use `--pretty` on any command. The first three commands accept `--top 1..50` (default 8) and `--focus text`. Focus matches a method substring without regard to case. The first match from the leaf contributes its weight once. Arrows point from the matched method to its callers. Overloads can share a display name.

## Output

Commands emit one JSON document with `schemaVersion: 1`. Help and version are plain text. Consumers should ignore additional fields. stderr belongs to the underlying collector.

| Field | Interpretation |
|---|---|
| `directory` | Absolute local path. Keep it private. |
| `tests[]` | TRX passed, failed and skipped counts, elapsed seconds, and seconds until the first executed case. Empty for live attach. |
| `profile.source`, `unit`, `weight` | Collector, denominator unit and total attributed weight. |
| `processes` | PID to number of included nonempty samples. Process IDs can change on each run. |
| `hottestSelf`, `leafModules` | Exclusive leaf shares. An unknown method can still have a known module. |
| `hottestInclusive`, `nonFrameworkInclusive` | Deduplicated stack presence. The second view filters common framework prefixes heuristically. Inclusive shares overlap. |
| `runtimeLeafBreakdown` | Linux leaf categories inferred from library and symbol names. Unsymbolized runtime work can hide GC and profiling helpers. |
| `inactiveThreadMs`, `emptyStackWeight` | Excluded SharpLsp weights. Inactive time sums across threads and can exceed elapsed time. |
| `unresolvedLeafPercent`, `warnings` | Symbol gaps and interpretation limits. Truncated call chains may still resolve the leaf. |
| `focus`, `matchedPercent`, `callers` | Matched share of all included weight and up to four frames per path. |

`compare` requires exactly one TRX per input. It compares the multiset of class, displayed case name and outcome, including duplicates. The signed change is 100 × (after / before − 1). Negative is faster. A successful comparison cannot establish equivalent hardware, inputs or build configuration.

## Exit status

- **0** means success.
- **1** means the test process failed, the TRX contains failures or it has no passing case. A report may still be available.
- **2** means invalid arguments, unavailable collector, invalid capture, or incomparable results. Inspect `error.code` and `error.message`. Calling without arguments prints usage.

For a small replay bundle, keep `stacks.tsv.gz` and the TRX for Linux captures, or `sharp.ndjson` for managed attach. Keep the full directory when investigating symbol resolution. Only open trusted traces.
