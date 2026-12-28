# Collector setup

## Linux process trees

Install Linux perf for your kernel and confirm `perf stat -e cpu-clock:u -- true` succeeds as the account that will run tests. Set `PERF` to an absolute executable path if needed. The tool records the selected process and descendants at a requested 199 Hz with frame pointers. Kernel CPU, off-CPU waits, independent servers and containers are outside this recording.

SmartProfile enables .NET perf maps for the child process. On Linux, JIT maps normally appear in `/tmp/perf-<pid>.map`. Native symbols improve attribution substantially. Install matching .NET runtime debug symbols or point `PERF_SYMFS` at a Linux perf symbol root containing the original binaries at their absolute paths with matching debug files under the adjacent `.debug` directories. Verify the match by build ID. Never substitute a debug-only file for the binary. ReadyToRun methods may remain unresolved.

## Managed attach

Use a trusted [SharpLsp](https://github.com/Nimblesite/SharpLsp) profiler engine. The protocol was tested with [v0.43.0](https://github.com/Nimblesite/SharpLsp/tree/v0.43.0/src/sidecars/SharpLsp.Profiler.Engine). The standalone Linux CLI tarball for this version lacks the engine. A source build works with a .NET SDK.

```sh
git clone --depth 1 --branch v0.43.0 https://github.com/Nimblesite/SharpLsp.git
dotnet publish SharpLsp/src/sidecars/SharpLsp.Profiler.Engine/SharpLsp.Profiler.Engine.csproj \
  -c Release -o "$PWD/engine"
export SHARPLSP_ENGINE="$PWD/engine/lsp-profiler-dotnet-engine"
smartprofile doctor
```

Use the executable with the .exe suffix on Windows. The target must have .NET diagnostics enabled and be visible to the same user. Choose the active worker PID. SmartProfile keeps stdin open, waits for the attach handshake, requests a stop and checks the final tick count. A process that exits early may yield a shorter capture.

SharpLsp samples managed threads via EventPipe. Its active flag classifies managed stacks. It cannot tell whether a thread was scheduled on a CPU at every instant. For native JIT or GC costs use Linux process-tree capture. For details see the [engine protocol](https://github.com/Nimblesite/SharpLsp/blob/v0.43.0/src/sidecars/SharpLsp.Profiler.Engine/Protocol.cs).
