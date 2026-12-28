# SmartProfile

[![CI](https://github.com/awork-io/smartprofile/actions/workflows/ci.yml/badge.svg)](https://github.com/awork-io/smartprofile/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/awork-io/smartprofile?color=512bd4)](https://github.com/awork-io/smartprofile/releases)
[![.NET 10](https://img.shields.io/badge/.NET-10-512bd4)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![License](https://img.shields.io/badge/license-Apache--2.0-blue)](https://github.com/awork-io/smartprofile/blob/main/LICENSE)

**Profile a .NET test run, find the expensive call path, and prove that the same tests got faster.**

SmartProfile is a command-line profiler for developers and coding agents. Each command returns one JSON document. Start with a short ranking, then inspect callers and the work below a method without rerunning the workload.

- **Capture from launch.** Follow TUnit into the child test host and include discovery, startup and teardown in the CPU recording.
- **Attach to a live process.** Get weighted managed stacks and available source locations through SharpLsp.
- **Replay offline.** Inspect the same capture on another machine without a profiler, a running process or a build.
- **Compare like for like.** Reject a timing comparison if a test disappeared, an argument changed its display name, or a passing test became a skip.

[Command reference](https://github.com/awork-io/smartprofile/blob/main/docs/cli.md) · [Collector setup](https://github.com/awork-io/smartprofile/blob/main/docs/collectors.md) · [Example capture](https://github.com/awork-io/smartprofile/tree/main/examples/checkout)

## Where does startup time go?

Focus on a startup method to separate the code that called it from the work it triggered.

```sh
smartprofile report profiles/before --focus StartAsync --top 5 |
  jq '.profile | {matchedPercent, callers, work: .subtree.children, leaves: .subtree.self}'
```

Use `subtree.inclusive` to find expensive methods several calls deeper. Each row gives the share of the selected work and of the whole recording. A high percentage inside a tiny branch can have little impact on the overall run.

## Try it in a minute

Install the .NET 10 SDK. From a clone, build the tool and replay the tiny synthetic checkout example. No external collector is needed for this example.

```sh
dotnet pack src/SmartProfile -c Release -o artifacts
dotnet tool install SmartProfile --source ./artifacts --tool-path ./artifacts/bin
./artifacts/bin/smartprofile report examples/checkout --focus Total --pretty
```

The example spends three of four active managed thread milliseconds in a recursive method. Each sample counts once for a given method, even when it appears twice on the stack.

```text
Checkout.Run     ████████████████████  100% inclusive    25% self
└─ Cart.Total    ███████████████        75% inclusive    75% self
```

For a global install, download the package from [Releases](https://github.com/awork-io/smartprofile/releases) into an empty `packages` directory and run `dotnet tool install --global SmartProfile --source ./packages` with that directory as the source. Check your environment with `smartprofile doctor`.

## Profile a TUnit class

From the test project directory, build once. Use a test assembly with Microsoft.Testing.Platform TRX reporting enabled. Replace the DLL and class with your own.

```sh
dotnet build -c Release
smartprofile run bin/Release/net10.0/Store.Tests.dll \
  --filter '/*/*/CheckoutTests/*' --out profiles/before --top 5
smartprofile report profiles/before --focus CalculateTax --pretty
```

Change one thing, rebuild with the same settings, and repeat the run into `profiles/after`. Then compare the TRX files.

```sh
smartprofile compare profiles/before profiles/after --pretty
```

Example output for a run that went from eight to six seconds

```json
{
  "schemaVersion": 1,
  "sameOutcomes": true,
  "before": { "passed": 12, "failed": 0, "skipped": 0, "elapsedSeconds": 8, "beforeFirstTestSeconds": 1 },
  "after": { "passed": 12, "failed": 0, "skipped": 0, "elapsedSeconds": 6, "beforeFirstTestSeconds": 1 },
  "elapsedChangePercent": -25
}
```

For performance decisions, repeat unprofiled runs in alternating order. You can compare their TRX files directly. Keep the CPU limit, build, database state and test selection consistent.

## Inspect a running service

```sh
smartprofile attach 1234 --seconds 10 --out profiles/request
smartprofile report profiles/request --focus Serialize --top 3
```

| Command | Measures | Needs |
|---|---|---|
| `run` | User-space CPU samples across a Linux process tree | Linux perf and a built TUnit DLL |
| `attach` | Active managed thread time for one PID | SharpLsp engine and diagnostic access |
| `report` | Saved stacks, hot methods and caller paths | A completed SmartProfile capture |
| `compare` | Elapsed time and test outcomes | Two TRX files or capture directories |
| `doctor` | Runtime and discovered collector paths | No collector |

**Read the denominator.** A method at 40% inclusive appears on 40% of the sampled weight. Removing it may save much less wall time. Other threads run concurrently, and a database server in another process has its own CPU budget. Managed samples can miss native work. Check `profile.warnings` and `unresolvedLeafPercent` before drawing conclusions.

## For coding agents

Keep stdout as JSON and stderr as collector diagnostics. Check the exit code, inspect `tests`, then follow a method from `profile.hottestSelf` or `profile.nonFrameworkInclusive` with `--focus`. The [v1 contract](https://github.com/awork-io/smartprofile/blob/main/docs/cli.md) explains units and errors.

```sh
smartprofile report profiles/before --top 3 | jq '.profile | {source, warnings, hottestSelf}'
```

## Privacy and licensing

Capture only workloads you control. Logs, TRX files, stack names, paths, command arguments and raw traces may contain confidential data. Keep capture directories private. Review even the compact output before sharing it.

SmartProfile is maintained by [awork](https://github.com/awork-io) under [Apache-2.0](https://github.com/awork-io/smartprofile/blob/main/LICENSE). [SharpLsp](https://github.com/Nimblesite/SharpLsp) and Linux perf are optional external programs distributed separately under their own licenses.
