Profile TUnit from startup on Linux, attach to a live .NET process with SharpLsp, replay saved profiles, and compare TRX results. The CLI emits versioned JSON for developers and agents.

### Install from this release

With the .NET 10 SDK and GitHub CLI installed, run the following in a fresh directory.

```sh
gh release download v0.1.0 -R awork-io/smartprofile -p '*.nupkg' -p SHA256SUMS
sha256sum -c SHA256SUMS
dotnet tool install --global SmartProfile --source . --version 0.1.0
smartprofile doctor
```

[Collector setup](https://github.com/awork-io/smartprofile/blob/v0.1.0/docs/collectors.md) · [Command reference](https://github.com/awork-io/smartprofile/blob/v0.1.0/docs/cli.md)

Linux perf and the SharpLsp engine are installed separately. Live attach reports active managed thread time. Linux launch capture reports sampled user CPU. Keep raw captures private.
