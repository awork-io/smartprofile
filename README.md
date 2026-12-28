# SmartProfile

[![CI](https://github.com/awork-io/smartprofile/actions/workflows/ci.yml/badge.svg)](https://github.com/awork-io/smartprofile/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/awork-io/smartprofile?color=512bd4)](https://github.com/awork-io/smartprofile/releases)
[![.NET 10](https://img.shields.io/badge/.NET-10-512bd4)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![License](https://img.shields.io/badge/license-Apache--2.0-blue)](https://github.com/awork-io/smartprofile/blob/main/LICENSE)

**Find what makes .NET tests and services slow, and prove that a change made them faster.**

SmartProfile is a command-line profiler for developers and coding agents. Each command returns one JSON document. Start with a short ranking, then inspect callers and the work below a method without rerunning the workload.

- **Capture from launch.** Follow TUnit into the child test host and include discovery, startup and teardown in the CPU recording.
- **See inside the framework.** Precompiled methods of .NET and ASP.NET Core have real names, not only a DLL name.
- **See compile time.** Know how much CPU the JIT compiler takes and which code causes it.
- **Measure a change.** Run the old and new build side by side and count CPU instructions. The result says whether the change is above the noise.
- **Attach to a live process.** Get managed stacks of a running service on Linux, macOS and Windows. No other tool is needed.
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

## Install

SmartProfile needs the .NET 10 runtime or later.

```sh
dotnet tool install --global SmartProfile
smartprofile doctor
```

## Try it in a minute

Clone the repository and replay the small synthetic checkout example. It needs no collector.

```sh
smartprofile report examples/checkout --focus Total --pretty
```

The example spends three of four samples in a recursive method. Each sample counts once for a given method, even when it appears twice on the stack.

```text
Checkout.Run     ████████████████████  100% inclusive    25% self
└─ Cart.Total    ███████████████        75% inclusive    75% self
```

## Profile a TUnit class

From the test project directory, build once. Use a test assembly with Microsoft.Testing.Platform TRX reporting enabled. Replace the DLL and class with your own.

```sh
dotnet build -c Release
smartprofile run bin/Release/net10.0/Store.Tests.dll \
  --filter '/*/*/CheckoutTests/*' --out profiles/before --top 5
smartprofile report profiles/before --focus CalculateTax --pretty
```

Rank the whole run first. `profile.jit` and `profile.namespaces` show costs that are spread over many methods.

```sh
smartprofile report profiles/before --top 6 | jq '.profile | {jit, namespaces}'
```

For example, these rows say that the run spends most of its compile time on expression trees, which one request to a new ASP.NET Core host can trigger for every endpoint.

```json
{
  "jit": { "percent": 40.68, "causedBy": [{ "name": "System.Reflection.Emit.DynamicMethod::CreateDelegate", "percent": 30.29 }] },
  "namespaces": [{ "name": "System.Linq.Expressions", "inclusivePercent": 37.65, "selfPercent": 1.22 }]
}
```

## Prove that a change helps

Keep a copy of the old output directory. Change one thing, rebuild with the same settings, and measure both builds.

```sh
smartprofile measure old/Store.Tests.dll bin/Release/net10.0/Store.Tests.dll \
  --filter '/*/*/CheckoutTests/*' --out profiles/measure --pretty
```

```json
{
  "instructions": { "before": 242000000000, "after": 121000000000, "changePercent": -50, "noisePercent": 0.9, "aboveNoise": true },
  "elapsedSeconds": { "before": 15.5, "after": 11, "changePercent": -29.03, "noisePercent": 3.1, "aboveNoise": true }
}
```

Both builds run at the same time, so other load on the machine affects them equally. Instruction counts usually repeat within a few percent, elapsed time often varies by 10% or more. The command fails if a test disappears or changes its outcome. To test a runtime setting, pass the same DLL twice with `--candidate-env DOTNET_TieredPGO=0`.

## Inspect a running service

```sh
smartprofile attach 1234 --seconds 10 --out profiles/request
smartprofile report profiles/request --focus Serialize --top 3
```

| Command | Measures | Needs |
|---|---|---|
| `run` | User-space CPU samples across a Linux process tree | Linux perf and a built TUnit DLL |
| `measure` | CPU instructions, CPU time and elapsed time of two builds | Linux perf and both test DLLs |
| `attach` | Active managed thread samples for one PID | The same user as the target process |
| `report` | Saved stacks, hot methods and caller paths | A completed SmartProfile capture |
| `timeline` | Active tests over time, idle start, slow classes and image pulls | A TRX file, also one from CI |
| `compare` | Elapsed time and test outcomes | Two TRX files or capture directories |
| `doctor` | Runtime and discovered collector paths | No collector |

**Read the denominator.** A method at 40% inclusive appears on 40% of the sampled weight. Removing it may save much less wall time. Other threads run concurrently, and a database server in another process has its own CPU budget. Managed samples can miss native work. Check `profile.warnings` and `unresolvedLeafPercent` before drawing conclusions.

## For coding agents

Keep stdout as JSON and stderr as collector diagnostics. Check the exit code, inspect `tests`, then read `profile.jit` and `profile.namespaces`, and follow a method with `--focus`. Use `measure` before you report an improvement. The [v1 contract](https://github.com/awork-io/smartprofile/blob/main/docs/cli.md) explains units and errors.

```sh
smartprofile report profiles/before --top 3 | jq '.profile | {source, warnings, hottestSelf}'
```

## Privacy and licensing

Capture only workloads you control. Logs, TRX files, stack names, paths, command arguments and raw traces may contain confidential data. Keep capture directories private. Review even the compact output before sharing it.

SmartProfile is maintained by [awork](https://github.com/awork-io) under [Apache-2.0](https://github.com/awork-io/smartprofile/blob/main/LICENSE). It uses the MIT-licensed [.NET diagnostics](https://github.com/dotnet/diagnostics) and [TraceEvent](https://github.com/microsoft/perfview) libraries. Linux perf is an optional external program under its own license.
