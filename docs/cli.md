# CLI contract · v1

Commands use case-sensitive option names. Quote the filter so the shell cannot expand the asterisks. Capture directories must be new.

```
smartprofile run <tests.dll> --filter <pattern> --out <directory>
smartprofile attach <pid> --seconds <1..3600> --out <directory>
smartprofile report <directory>
smartprofile measure <old tests.dll> <new tests.dll> --filter <pattern> --out <directory> [--rounds 1..20] [--candidate-env NAME=value]
smartprofile timeline <run> [--top 1..50]
smartprofile compare <before> <after>
smartprofile doctor
```

Use `--pretty` on any command. `run`, `attach` and `report` accept `--top 1..50` (default 8) and `--focus text`. Focus matches a method substring without regard to case. Each stack contributes once. Caller paths start at the match closest to the leaf. The subtree uses the outermost match. Arrows point from the matched method to its callers. Overloads can share a display name.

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
| `jit` | Share of samples inside the JIT compiler, and the nearest managed method that caused the compile. Null for live attach. |
| `namespaces` | `inclusivePercent` counts stacks that contain the namespace. `selfPercent` counts stacks where it is nearest to the leaf. Threading, compiler services and test framework namespaces are left out. |
| `runtimeLeafBreakdown` | Linux leaf categories inferred from library and symbol names. Unsymbolized runtime work can hide GC and profiling helpers. |
| `inactiveThreadSamples`, `emptyStackWeight` | Samples of waiting or native threads and samples without a stack. Not part of `weight`. |
| `unresolvedLeafPercent`, `warnings` | Symbol gaps and interpretation limits. Truncated call chains may still resolve the leaf. |
| `focus`, `matchedPercent`, `callers` | Matched share of all included weight and up to four frames per path. |
| `subtree.weight` | Weight of matching stacks. The subtree is null for an absent or unmatched focus. |
| `subtree.children` | Direct calls beneath the outermost match, including `[self]` when it is the leaf. |
| `subtree.inclusive` | Descendants anywhere below that match, counted once per distinct name per stack. Shares can overlap. |
| `subtree.self` | Leaf methods where the matched stacks spent their time. |

Each subtree row gives both `percentOfFocus` and `percentOfTotal`. For example, a method in half of a 20% subtree accounts for 10% of all weight. Each ranking respects `--top`. Recursion counts once toward the match, even when several frames contain the search text.

`measure` runs both builds at the same time, three rounds by default. `instructions`, `cpuSeconds` and `elapsedSeconds` each give the median `before` and `after`, the signed `changePercent`, and `noisePercent`, the largest spread within one build. `aboveNoise` is true when the change is larger than that spread. With one round both noise fields are null. `instructions` is null without a hardware counter. The command stops after the first round in which a class, case or outcome differs, and names examples.

`timeline` reads one TRX and shows wall time, not CPU time. `steps` splits the run into 20 equal parts. `activeTests` is the average number of tests in progress, `started` counts tests that began in the step, and `busiestClasses` names up to three classes. A low `activeTests` means that tests wait for a start hook, a parallel limit or each other. `testSeconds` adds up test durations, so parallel tests can exceed the elapsed time. `imagePulls` comes from Testcontainers output and gives the time since its previous log line in the same test output, or in any output when there is none. Treat it as an estimate. The command exits with 0 for readable runs, even when tests failed.

`compare` requires exactly one TRX per input. It compares the multiset of class, displayed case name and outcome, including duplicates. The signed change is 100 × (after / before − 1). Negative is faster. A successful comparison cannot establish equivalent hardware, inputs or build configuration.

## Exit status

- **0** means success.
- **1** means the test process failed, the TRX contains failures or it has no passing case. A report may still be available.
- **2** means invalid arguments, unavailable collector, invalid capture, or incomparable results. Inspect `error.code` and `error.message`. Calling without arguments prints usage.

For a small replay bundle, keep `stacks.tsv.gz` and the TRX for Linux captures, or `stacks.tsv.gz` and `attach.json` for managed attach. Keep the full directory when investigating symbol resolution. Only open trusted traces.
