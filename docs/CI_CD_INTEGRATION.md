# CI/CD Integration

NextUnit test projects are Microsoft.Testing.Platform applications. The `NextUnit` package supplies
the generated entry point, framework registration, analyzers, and TRX reporter.

## Repository setup

The .NET 10 SDK selects a test runner at repository scope. Add `global.json` next to the solution:

```json
{
  "test": {
    "runner": "Microsoft.Testing.Platform"
  }
}
```

This repository includes that file. With it, use the MTP form of the .NET 10 CLI:

```bash
dotnet test
dotnet test --solution MySolution.slnx
dotnet test --project tests/MyProject.Tests/MyProject.Tests.csproj
```

Without `global.json`, a single project can always run directly:

```bash
dotnet run --project tests/MyProject.Tests/MyProject.Tests.csproj
```

## TRX reports

The main package includes `Microsoft.Testing.Extensions.TrxReport`. Starting with 4.1.0,
`NextUnit.Platform` implements `ITrxReportCapability` so the examples below can write TRX reports.
On earlier versions, the reporter can fail after all tests pass. Omit the report options and
upload step on those versions.

The reported duration spans the first attempt through final cleanup, including retry delays.
A test that skips at runtime retains its output and elapsed
time. A test skipped before execution has no measured duration. If a file disappears before
reporting, the platform keeps its artifact metadata. The VSTest adapter reports the unavailable
file as a message and omits its attachment link.

For one project, choose a filename explicitly. For a solution, let each test host generate
its own filename to avoid overwriting reports.

```bash
dotnet test --project tests/MyProject.Tests/MyProject.Tests.csproj \
  --results-directory TestResults \
  --report-trx \
  --report-trx-filename results.trx
```

For `dotnet run`, put test-application arguments after `--`:

```bash
dotnet run --project tests/MyProject.Tests/MyProject.Tests.csproj -- \
  --results-directory TestResults \
  --report-trx \
  --report-trx-filename results.trx
```

## GitHub Actions

### Share only JSON and HTML

For development builds after 4.2.0, use the [shared report workflow](../samples/ci-shared-reports.yml)
with its [upload check](../samples/check-shared-reports.py). To try it on trusted pushes to `main`, copy
the YAML into `.github/workflows/`, keep the Python file in `samples/` and set `PROJECT` to one NextUnit
MTP test project. The sample targets .NET 10 and uses Python 3 on the Ubuntu runner.

The test step sets `NEXTUNIT_SHARED_DIAGNOSTICS=1` and ignores local launch profiles that might override it.
It discards the test command's stdout and stderr. A test failure still fails the job. Build logs remain
visible to job readers. Reproduce failures privately when you need detailed diagnostics.

Always create a new, empty directory for each test run, as the example does under `RUNNER_TEMP`.
The next step checks both reports, even on failure. It rejects missing, incomplete, empty, mismatched
or detailed reports. Only `run.json` and `run.html` are uploaded, with three days of retention.
The check accepts only known JSON fields and the expected HTML metadata. Review format changes before
updating the script to accept a new writer.

Use this only for reviewed code on an isolated runner. A test can write its own files, replace reports
or forge the markers. Anyone with access to the artifact can see public names and keys.
Review them before enabling uploads and
[inspect both files](TEST_REPORTS.md#share-a-report) before forwarding them outside the repository.

### Keep TRX for internal use

This example uploads TRX files. They can include host names, paths and diagnostics.
Use it only where everyone with artifact access may see those details.

```yaml
name: Tests

on: [push, pull_request]

permissions:
  contents: read

jobs:
  test:
    runs-on: ubuntu-latest

    steps:
    - uses: actions/checkout@v7

    - uses: actions/setup-dotnet@v6
      with:
        dotnet-version: '10.0.x'

    - run: dotnet restore MySolution.slnx

    - name: Run tests
      run: |
        dotnet test --solution MySolution.slnx \
          --configuration Release \
          --no-restore \
          --results-directory TestResults \
          --report-trx

    - name: Upload test results
      if: always()
      uses: actions/upload-artifact@v7
      with:
        name: test-results
        path: TestResults/**/*.trx
```

## Azure Pipelines

```yaml
steps:
- task: UseDotNet@2
  inputs:
    packageType: sdk
    version: '10.0.x'

- script: dotnet restore MySolution.slnx
  displayName: Restore

- script: >
    dotnet test --solution MySolution.slnx
    --configuration Release
    --no-restore
    --results-directory $(Agent.TempDirectory)/TestResults
    --report-trx
  displayName: Test

- task: PublishTestResults@2
  condition: always()
  inputs:
    testResultsFormat: VSTest
    testResultsFiles: '$(Agent.TempDirectory)/TestResults/**/*.trx'
```

## Filtering

NextUnit supports command-line filters for direct project execution:

```bash
dotnet run --project tests/MyProject.Tests -- --test-class CalculatorTests
dotnet run --project tests/MyProject.Tests -- --test-name "Add_*"
dotnet run --project tests/MyProject.Tests -- --category Integration
dotnet run --project tests/MyProject.Tests -- --exclude-category Slow
```

`--test-class` matches the class name with or without its namespace.
`--test-name` matches the display name, which defaults to the method name. The `Add_*` example
selects four cases from the [calculator example](GETTING_STARTED.md#writing-your-first-test).
The category examples require tests with matching metadata.

Environment variables work in local shells and CI systems:

```bash
NEXTUNIT_INCLUDE_CATEGORIES=Unit dotnet run --project tests/MyProject.Tests
NEXTUNIT_EXCLUDE_TAGS=Flaky dotnet run --project tests/MyProject.Tests
```

CLI options replace environment defaults only for the same filter. Include filters combine with
OR, and exclusions take precedence. For example, with `NEXTUNIT_INCLUDE_CATEGORIES=Unit`,
`--test-name "Add_*"` also runs every Unit test. Unset the category variable before running
by name alone.

## Dependency vulnerability gate

This section describes how the NextUnit repository gates its own dependencies. It is not something
the `NextUnit` package requires of your project, but the shape is reusable.

The repository checks share one script, `.github/scripts/check-dependency-vulnerabilities.ps1`, which reads
`dotnet list <solution> package --vulnerable --include-transitive --format json`:

- The `Security Scan` job in `.github/workflows/dotnet.yml` runs on pull requests. It scans the head
  revision and the base revision, then fails only on vulnerabilities the base revision does not
  already have. Adding a vulnerable package, or moving a package into a vulnerable range, fails the
  pull request. An advisory published against a package the base branch already carries does not,
  because that finding belongs to everyone rather than to the pull request that happens to be open.
- The `Vulnerability Scan` job in `.github/workflows/nightly.yml` runs on the nightly schedule with
  no baseline, so it fails on every vulnerability the solution resolves. This is where packages
  already on `main` are held; a red nightly blocks nobody's pull request.

A finding is identified by project, target framework, package, and advisory. Pulling a package that
a test project already carries into a shipped project is therefore still new. The resolved version
is deliberately not part of that identity: moving between two versions that share one advisory makes
nothing worse, and failing on it would block the dependency bumps that eventually clear the advisory.

Both jobs scan `NextUnit.slnx` plus the two package smoke projects, which belong to no solution. The
script also fails when it finds a `.csproj` in the tree that none of its targets reach, so a new
project cannot go unscanned by being left out of the solution. A target may pin one MSBuild property
as `project.csproj|Name=Value`. Both jobs scan the default NextUnit configuration and the
TUnit, xUnit, NUnit, and MSTest configurations of `tools/speed-comparison`.

Package integration audits the temporary VSTest project before its intentional test failure and the
Linux Native AOT packages before publishing the executable. Nightly also audits the AOT sample.
For AOT, the scanner also checks the runtime-specific target in `project.assets.json` against
[NuGet advisory data](https://learn.microsoft.com/en-us/nuget/api/vulnerability-info) because the
package list can omit dependencies that appear only in that target.
These checks and the [release checks](RELEASE_PROCESS.md) use `-RestoredOnly` to inspect the
existing assets of each named target without replacing its restore settings. A missing project
result, scan failure, expired exception, or unapproved vulnerability fails these checks.

NuGet audit still runs on every restore, but `Directory.Build.props` keeps `NU1901` through `NU1904`
out of `TreatWarningsAsErrors`. As errors they would fail restore for every contributor the moment
an advisory was published, which is the outcome the two jobs above exist to avoid.

### Allowlist

Advisories that cannot be cleared by upgrading a package this repository controls go in
`.github/vulnerability-allowlist.txt`, one entry per line:

```text
GHSA-59j7-ghrg-fj52  System.IdentityModel.Tokens.Jwt  2026-09-15  Only the sample reaches it; fixed in 10.0.11.
```

The four fields are the GitHub advisory identifier, the package the advisory is allowed for, a UTC
expiry date as `YYYY-MM-DD`, and a reason. Naming the package keeps an exception from reaching
further than it was reviewed for, since one advisory often affects several packages and each needs
its own line. Blank lines and lines starting with `#` are ignored; any other line that does not
match the format fails the scan rather than being skipped, so a typo cannot silently change what is
allowed. Because the file is committed, adding or extending an entry goes through pull request
review.

Expiry is what keeps the list honest:

- An entry is honored through the end of its expiry date and ignored afterwards, so an expired entry
  stops suppressing anything.
- An expiry more than 90 days out is rejected outright, so a date cannot stand in for never.
- The pull request gate reports an expired entry as a warning. It does not fail on expiry alone,
  since the date passing is not the fault of whoever opened the pull request.
- The nightly scan fails on an expired entry, and keeps failing until the entry is removed, renewed
  with a fresh reason, or made unnecessary.
- The nightly scan also reports entries that match no resolved package, which is the signal to
  delete them.

## CI guardrails

- Restore once, then use `--no-restore` for deterministic test jobs.
- Keep `global.json` at the solution root so local and CI runner selection match.
- Use `--minimum-expected-tests N` to enforce a minimum count per test host.
- Upload TRX files under `if: always()` so failures retain diagnostics.
- Run Release builds for performance-sensitive suites.
