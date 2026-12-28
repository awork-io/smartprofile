Find what makes .NET tests and services slow, and prove that a change made them faster.

### New in 0.4.1

- **`timeline`** shows where the wall time of a test run goes: seconds before the first test, active tests over time, slow classes and container image pulls. It reads any TRX, so you can analyze a CI run without repeating it.
- Tests that fail in a class hook no longer give a negative `beforeFirstTestSeconds`.

### Install

```sh
dotnet tool install --global SmartProfile --version 0.4.1
smartprofile doctor
```

[Collector setup](https://github.com/awork-io/smartprofile/blob/v0.4.1/docs/collectors.md) · [Command reference](https://github.com/awork-io/smartprofile/blob/v0.4.1/docs/cli.md)
