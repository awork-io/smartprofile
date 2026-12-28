# SmartProfile

**Find where a .NET test run spends CPU time.** Profile a TUnit test selection from launch, attach to a running .NET process, or inspect a saved capture. SmartProfile writes a single JSON document to stdout so agents can follow a hot method back to its callers.

SmartProfile is an Apache-2.0 .NET tool in initial development. Linux capture uses `perf`. Managed attach uses the [SharpLsp profiler engine](https://github.com/Nimblesite/SharpLsp) via EventPipe. Both collectors run separately. Keep raw profiles private.
