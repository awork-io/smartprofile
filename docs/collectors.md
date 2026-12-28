# Collector setup

## Linux process trees

Install Linux perf for your kernel and confirm `perf stat -e cpu-clock:u -- true` succeeds as the account that will run tests. Set `PERF` to an absolute executable path if needed. The tool records the selected process and descendants at a requested 199 Hz with frame pointers. Kernel CPU, off-CPU waits, independent servers and containers are outside this recording.

SmartProfile enables .NET perf maps for the child process. On Linux, JIT maps normally appear in `/tmp/perf-<pid>.map`. Native symbols improve attribution substantially. Install matching .NET runtime debug symbols or point `PERF_SYMFS` at a Linux perf symbol root containing the original binaries at their absolute paths with matching debug files under the adjacent `.debug` directories. Verify the match by build ID. Never substitute a debug-only file for the binary. `PERF_SYMFS` must be a directory.

Precompiled (ReadyToRun) framework methods are not in perf maps. The runtime reports the address of each one on first use, and SmartProfile saves these events as `methods-<pid>.nettrace`. No setup is needed. Native runtime methods without symbols still count in `leafModules` and `jit`.

## Instruction counts

`measure` reads `instructions:u` from Linux perf. `smartprofile doctor` shows if the counter works. Many virtual machines do not offer it. Then `instructions` is null, and you must judge by CPU and elapsed time.

## Managed attach

`attach` uses the diagnostics port of the .NET process and works on Linux, macOS and Windows. The target must run as the same user with .NET diagnostics enabled. For a container, run SmartProfile in the container or share its `/tmp`. A process that exits early gives a shorter capture.

The runtime samples all managed threads. Threads that wait or run native code count in `inactiveThreadSamples`. The runtime cannot tell whether a thread had a CPU at that moment. For native JIT or GC costs use `run`.
