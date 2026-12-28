# Contributing to SmartProfile

Use the .NET 10 SDK and Python 3.12. Run the package checks from the repository root in a clean checkout.

```sh
dotnet pack src/SmartProfile -c Release -o artifacts
dotnet tool install SmartProfile --source ./artifacts --tool-path ./artifacts/bin
PATH="$PWD/artifacts/bin:$PATH" python3 tests/test_cli.py
```

Keep stdout machine-readable. Preserve JSON field meanings, exit statuses and measurement units across compatible releases. Add a black-box case for each change. Exercise collector changes against a local workload and replay the result offline. Share synthetic fixtures only.

## Maintainers

Update the project version and release notes together. A matching version tag builds and tests the package, then attaches it to GitHub with its SHA-256 checksum. NuGet publishing is a separate manual run on that tag. Use an organization-owned trusted publishing policy for GitHub repository `awork-io/smartprofile`, workflow `release.yml`, environment `main`. Set the repository variable `NUGET_POLICY_CREATOR` to the NuGet username of the policy creator. Confirm the policy owner is `awork` before dispatching with `publish` enabled.
