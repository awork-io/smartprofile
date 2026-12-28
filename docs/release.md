Find what makes .NET tests and services slow, and prove that a change made them faster.

### New in 0.3.0

- **`measure`** runs an old and a new build side by side, counts CPU instructions, and says whether the change is above the noise.
- **Framework methods have names.** Precompiled .NET and ASP.NET Core methods no longer show as `[unknown] <dll>`.
- **`jit` and `namespaces`** show compile time, its cause, and costs that are spread over many methods.
- **`attach` needs no other tool.** It uses the .NET diagnostics port. SharpLsp is no longer used. Attach captures from earlier versions cannot be replayed, and `inactiveThreadMs` is now `inactiveThreadSamples`.

### Install

```sh
dotnet tool install --global SmartProfile --version 0.3.0
smartprofile doctor
```

[Collector setup](https://github.com/awork-io/smartprofile/blob/v0.3.0/docs/collectors.md) · [Command reference](https://github.com/awork-io/smartprofile/blob/v0.3.0/docs/cli.md)
