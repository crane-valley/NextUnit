# NextUnit

[![.NET](https://github.com/crane-valley/NextUnit/actions/workflows/dotnet.yml/badge.svg)](https://github.com/crane-valley/NextUnit/actions/workflows/dotnet.yml)
[![NuGet](https://img.shields.io/nuget/v/NextUnit.svg)](https://www.nuget.org/packages/NextUnit/)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)

A modern, high-performance test framework for .NET 10+ with zero-reflection execution and xUnit-style assertions.

This README, like the rest of the documentation on `main`, describes NextUnit as it stands there while pinning the
latest released version, so between releases it can mention an API the pinned version does not ship yet; to read it as
it stood for an earlier release, check out that release's git tag.

## Features

- **Zero-reflection execution** - Source generators produce delegate-based test registry
- **Familiar assertions** - `Assert.Equal`, `Assert.True`, `Assert.Throws`, `Assert.Same`, `Assert.DoesNotThrow`, etc.
- **Async tests** - Tests and hooks accept `Task`, `Task<T>`, `ValueTask`, and `ValueTask<T>` without nested tasks
- **Multi-scope lifecycle** - `[Before]`/`[After]` at Test, Class, Assembly, or Session level, with
  Test and Class hooks inherited from base test classes
- **Fine-grained parallelism** - `[ParallelLimit(N)]`, `[NotInParallel("key")]`, `[ParallelGroup]`
- **Execution priority** - `[ExecutionPriority(N)]` for controlling test execution order
- **Parameterized tests** - `[Arguments]`, `[TestData]`, `[Matrix]`, and typed per-row metadata
- **Async data sources** - `[TestData]` accepts `IAsyncEnumerable<T>` and task-wrapped collection members
- **Deferred data sources** - opt a very large `[TestData]` source out of discovery-time enumeration
- **Combined data sources** - `[Values]`, `[ValuesFromMember]`, `[ValuesFrom<T>]` with Cartesian product
- **Class data source** - `[ClassDataSource<T>]` with shared instance support
- **Category/Tag filtering** - `[Category]`, `[Tag]` with CLI and environment variable support
- **Selective retry** - `[Retry(N)]`, or `[Retry<TPolicy>(N)]` with an async `IRetryPolicy` that decides
  per exception; the attempt number is on `ITestContext` and the attempt count reaches the failure output
- **Deterministic culture** - `[Culture]`, `[UICulture]`, `[InvariantCulture]` at assembly, class, or
  method level, restored after every test and isolated from tests running in parallel
- **Test dependencies** - `[DependsOn]` for ordered execution with `ProceedOnFailure` option
- **Explicit tests** - `[Explicit]` to exclude from default runs
- **Roslyn analyzers** - Compile-time test validation
- **Microsoft.Testing.Platform integration** - Works with `dotnet run`, `dotnet test`, and IDE test explorers
- **ASP.NET Core integration** - `NextUnit.AspNetCore` package for web API testing
- **Native AOT compatible**

## Quick Start

### New Project

```bash
dotnet new install NextUnit.Templates
dotnet new nextunit -n MyProject.Tests
dotnet run --project MyProject.Tests -- --minimum-expected-tests 1
```

The generated project references only `NextUnit`. Its single example test, `AddsTwoNumbers`, should pass.
To [rerun just that case](docs/GETTING_STARTED.md#discover-tests-and-rerun-a-single-case),
open the project directory and use its test ID.

In templates after 4.2.0, [`--use-mtp`](docs/GETTING_STARTED.md#standalone-project-with-dotnet-test)
creates a standalone `global.json` for `dotnet test` with the SDK version running `dotnet new`.
Omit this option to inherit a repository's SDK and runner settings.
If the SDK selects VSTest or rejects `--project` with `MSB1001`, use
`dotnet run -- --minimum-expected-tests 1` in the generated project directory.
The `NEXTUNIT-RUNNER` warning can also show a command to use from the parent directory.

### Existing Project

```bash
dotnet add package NextUnit
```

When migrating tests, [enable the NU0025 warning](docs/GETTING_STARTED.md#collection-assertions)
for array and list comparisons. Check whether [exception assertions](docs/GETTING_STARTED.md#exception-assertions)
should allow subclasses.

### Project Configuration

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="NextUnit" Version="4.2.0" />
  </ItemGroup>
</Project>
```

### Writing Tests

```csharp
using System;
using NextUnit;

public class CalculatorTests
{
    [Test]
    public void Add_ReturnsSum()
    {
        Assert.Equal(4, 2 + 2);
    }

    [Test]
    public void Divide_ThrowsOnZero()
    {
        int divisor = 0;
        Assert.Throws<DivideByZeroException>(() => { _ = 1 / divisor; });
    }

    [Test]
    [Arguments(2, 3, 5)]
    [Arguments(-1, 1, 0)]
    public void Add_Parameterized(int a, int b, int expected)
    {
        Assert.Equal(expected, a + b);
    }
}
```

### Running Tests

```bash
dotnet run --project MyProject.Tests -- --minimum-expected-tests 1
dotnet test  # With Microsoft.Testing.Platform selected in global.json
```

In development builds after 4.2.0, append `--nextunit-html run.html` for an offline
[browser report](docs/TEST_REPORTS.md) or `--nextunit-json run.json` for automated analysis.
Use fresh paths and check the process exit code as well as the results.

The `global.json` runner setting requires the .NET 10 SDK or later.
If `dotnet test` reports that the VSTest target is no longer supported, run the first command
above. It needs no repository-level configuration. To use `dotnet test` across a repository of
Microsoft.Testing.Platform projects, merge this setting into the root `global.json`. Keep any
existing SDK settings.

```json
{
  "test": {
    "runner": "Microsoft.Testing.Platform"
  }
}
```

The runner selection affects every project using this file. In a mixed repository, use
`dotnet run` for the generated project to keep other projects on their current runner.

### Individual packages and legacy VSTest

For a legacy VSTest project, reference `Microsoft.NET.Test.Sdk`, `NextUnit.TestAdapter`, and
`NextUnit.Generator`. Use matching NextUnit package versions and select VSTest for this project.
The adapter supplies Core and discovers tests through the registry generated at compile time.
For the Microsoft.Testing.Platform runner, use the single `NextUnit` reference shown above.

Core supplies the runtime. The standalone Generator emits a registry for a library and requires
`NextUnit.Platform` to generate an executable entry point. Only the `NextUnit` meta-package ships
the validation analyzers. It also includes the generator, so remove a separate generator reference
when migrating. A project referencing a NextUnit test project stays a regular project by default.
To run tests there, reference `NextUnit` directly or set `NextUnitEnableTestProject` to `true`.

For a smaller [standalone test executable](docs/GETTING_STARTED.md#optional-standalone-executable),
reference `NextUnit.Platform` and `NextUnit.Generator` directly. Run it with `dotnet run` or select
the Microsoft.Testing.Platform runner for `dotnet test`. This setup omits the analyzers and TRX reporter.

The [optional test index](docs/TEST_INDEX.md) lets a developer or an AI
check static test UIDs from a trusted build without starting the test application.

## Assertions

| Category | Methods |
| -------- | ------- |
| Basic | `Equal`, `NotEqual`, `True`, `False`, `Null`, `NotNull` |
| Identity | `Same`, `NotSame`, `Fail` |
| Types | `IsType<T>`, `IsNotType<T>`, `IsAssignableFrom<T>`, `IsNotAssignableFrom<T>` |
| Collections | `Contains`, `DoesNotContain`, `NotSequenceEqual`, `Empty`, `NotEmpty`, `Single`, `All`, `AllAsync`, `Collection`, `Distinct` |
| Strings | `StartsWith`, `EndsWith`, `Contains`, `DoesNotContainSubstring`, `Matches`, `DoesNotMatch` |
| Dates | `Equal(expected, actual, precision)` with a `TimeSpan` |
| Numeric | `InRange`, `NotInRange`, `Equal(expected, actual, precision)`, `Equal(expected, actual, tolerance)`, `NotEqual(expected, actual, tolerance)` |
| Exceptions | `Throws<T>`, `ThrowsAsync<T>`, `ThrowsExactly<T>`, `ThrowsExactlyAsync<T>`, `DoesNotThrow`, `DoesNotThrowAsync`, `RecordException`, `RecordExceptionAsync` |
| Advanced | `Equivalent`, `Subset`, `Disjoint` |

## Lifecycle Hooks

```csharp
public class DatabaseTests
{
    [Before(LifecycleScope.Test)]   // Before each test
    public void Setup() { }

    [After(LifecycleScope.Test)]    // After each test
    public void Cleanup() { }

    [Before(LifecycleScope.Class)]  // Once before all tests in class
    public void ClassSetup() { }

    [Test]
    public void MyTest() { }
}
```

Scopes: `Test`, `Class`, `Assembly`, `Session`. An `Assembly` or `Session` hook must be `static`; on
an instance method that scope is dropped from the registry without a diagnostic, while the same
method's `Test` and `Class` scopes still run.

Since 3.0.0, `Test` and `Class` hooks and the configuration attributes declared on a base test class
apply to the classes derived from it: `[Before]` runs base first, `[After]` unwinds derived first, and
`[After]` runs after a failing `[Before]` or a failing test for the classes the setup reached.
`Assembly` and `Session` hooks are not inherited; they belong to the assembly that declared them.
To opt one derived class out of an inherited hook, override a `virtual` or `abstract` hook with an
empty body; a non-virtual hook has no per-class opt-out, so make it `virtual` in the base class or
move it down to the classes that want it. Hiding it with `new` adds a second hook instead of
replacing the inherited one. See
[Inheritance from a base test class](docs/GETTING_STARTED.md#inheritance-from-a-base-test-class).

## Parallel Execution

```csharp
[NotInParallel]      // Run tests serially
public class SlowTests { }

[ParallelLimit(2)]   // Max 2 concurrent tests
public class ModerateTests { }
```

## Filtering

```csharp
[Category("Integration")]
[Tag("Slow")]
public class MyTests { }
```

```bash
# Environment variables
NEXTUNIT_INCLUDE_CATEGORIES=Integration dotnet run --project MyProject.Tests
NEXTUNIT_EXCLUDE_TAGS=Slow dotnet run --project MyProject.Tests
```

## Limiting test output

Set `NEXTUNIT_MAX_OUTPUT_CHARS=65536` to keep up to 65,536 UTF-16
code units of `ITestOutput` per attempt, including line endings. The default keeps all output.
Use `0` to discard user output and keep retry failure summaries.
See [Limiting captured output](docs/GETTING_STARTED.md#limiting-captured-output) for details.

## Structural diagnostics

Enable `NextUnit.StructuralDiagnostics` to show runtime UIDs for
argument cases and omit input values from built-in comparison previews. The default keeps
detailed diagnostics. Explicit messages, logs, exceptions and data keys can still show values.
See [Structural diagnostics](docs/GETTING_STARTED.md#structural-diagnostics) for setup and reruns.

For CI logs or reports that others will read, set `NEXTUNIT_SHARED_DIAGNOSTICS=1` in the test
process. This also hides private messages, stack traces, tags, captured output and attachments
from NextUnit results. Public UIDs and direct console writes remain visible. See
[Shared diagnostics](docs/GETTING_STARTED.md#shared-diagnostics) for scope and host setup.
Use the [GitHub Actions example](docs/CI_CD_INTEGRATION.md#share-only-json-and-html) to save only JSON and HTML.

## Independent data by key

Use `[Test, KeyedData("us"), KeyedData("jp")]` on a test that takes a
string key. Load the input in the test body so a rerun of `PriceAsync[key-us]` reads only the US
fixture. Reordering the keys keeps the UIDs stable. Use public labels because keys appear in UIDs.
See [Independent data by key](docs/GETTING_STARTED.md#independent-data-by-key) for a complete example.

## Compact repeat registration

The generated registry stores the repeat count of a static test once, so a large `[Repeat]` does not
grow it. This covers plain tests, inline arguments and matrix combinations. Each iteration still gets
its own descriptor, UID and display name, and `[Repeat(1)]` keeps its `#0` suffix. Runtime providers
keep their existing discovery behavior.

This needs no setting when all NextUnit packages come from the same release. A project that
combines this generator with an older `NextUnit.Core` keeps the previous registry layout. Only such a
project can still use `NextUnitCompactRepeats` to emit one registration loop for each repeated input:

```xml
<PropertyGroup>
  <NextUnitCompactRepeats>true</NextUnitCompactRepeats>
</PropertyGroup>
```

## Expansion Limits

`[Matrix]`, `[Arguments]`, `[Repeat]`, and parameter-level data sources (`[Values]`,
`[ValuesFromMember]`, `[ValuesFrom]`) multiply, so a small edit can ask for millions of test cases.
NextUnit caps those at **10000** test cases per test method and fails fast instead of expanding. The
generator reports `NEXTUNIT013` at compile time for an expansion it can size from the attributes
alone -- `[Matrix]`, `[Arguments]`, `[Repeat]`, and combinations whose parameters are all `[Values]`.
A combined data source that includes a runtime-resolved member (`[ValuesFromMember]`, `[ValuesFrom]`)
has a size known only once that member runs, so its cap is enforced at discovery, which throws when
the resolved product exceeds the limit. Neither ever truncates -- a shortened run would report green
over tests that never ran.

`[Repeat]` multiplies every data source like any other factor: `[Repeat(5)]` beside `[Values(1, 2)]`,
`[TestData(nameof(Rows))]`, or `[ClassDataSource<Rows>]` runs five test cases per combination or per
row, each carrying the same `#n` id suffix a repeated `[Arguments]` case gets. For these three the
product is formed at discovery rather than at build time, because a parameter source, a member, and
a data source class all have a length that is known only once they run -- or during execution, for a
`[TestData]` source that defers its enumeration.

The per-method cap covers the expansions NextUnit performs itself. It does not limit how many rows a
`[TestData]` or `[ClassDataSource]` member returns, because that member is your code: bounding its
row count would not bound its running time, and a large row set is a supported case. For `[TestData]`,
`DeferredEnumeration` keeps discovery cheap over a large source by reporting one placeholder and
enumerating rows only during execution; `[ClassDataSource]` has no deferred mode and always
materializes its rows at discovery. A `[Repeat]` count beside either is capped even though the rows
are not: the count is written in your attribute rather than returned by your code, so discovery
refuses a count larger than the cap and says so, without ever bounding the rows it multiplies. Within
the cap, a deferred source keeps its single placeholder whatever the count is, and the rows it expands
into during execution carry the repeat suffix like any other row.

Raise the cap for the project, which raises it in both places:

```xml
<PropertyGroup>
  <NextUnitMaxTestCasesPerMethod>50000</NextUnitMaxTestCasesPerMethod>
</PropertyGroup>
```

For data expanded at runtime, override the discovery limit for a single run:

```bash
NEXTUNIT_MAX_TEST_CASES_PER_METHOD=70000 dotnet run --no-build --project MyProject.Tests
```

| Stage | Limit | Example |
| --- | --- | --- |
| Compilation | `NextUnitMaxTestCasesPerMethod` or 10000 | Three `[Arguments]` rows with a project limit of 1 fail with `NEXTUNIT013`. |
| Runtime expansion | `NEXTUNIT_MAX_TEST_CASES_PER_METHOD`, then the compiled project limit, then 10000 | Setting the variable to 1 rejects three `[Values]` combinations at discovery. |

The environment variable cannot rescue a build that exceeds the generator limit or reduce the set
of fixed cases already compiled into the registry. Change the project property and rebuild for those.
A combination of literal `[Values]` is checked at both stages.

Use a positive 32-bit integer. An invalid project property fails compilation with `NEXTUNIT014`.
An invalid environment value fails when a runtime expander reads it. A run containing only fixed
cases can succeed without reading the variable.

A test project built by an earlier NextUnit carries no cap in its registry, and discovery reads the
10000 default for it. Rebuild it to have the property propagate.

### Optional limit for dynamic rows

Set `NEXTUNIT_MAX_SOURCE_CASES` to limit the number of cases
expanded from each `[TestData]` or `[ClassDataSource]` declaration. Leave it unset or empty
for unlimited rows. A nonempty value must contain only decimal digits and represent a positive
32-bit integer. A source that is never expanded does not read the setting.

```bash
NEXTUNIT_MAX_SOURCE_CASES=1000 dotnet run --no-build --project MyProject.Tests
```

With `[Repeat(4)]`, the example accepts 250 rows. A 251st row fails the source before any
of its tests run. Rows count before row-level filtering. A second declaration gets its own
limit, while multiple types in one class source share one allowance. The existing limit on
the declared repeat count still applies.

Eager sources fail during discovery. Check the process exit code and console output even if
the TRX file is empty. A deferred source keeps its one placeholder and reports a failure for
that group during execution. Other groups may still run. With a limit, synchronous discovery
buffers a source until it fits. Detecting overflow requires advancing to the next row. This
cannot bound work inside the provider, row sizes, or the total across all sources.

## Performance

The [PR #335 run](https://github.com/crane-valley/NextUnit/actions/runs/50954937627) on
December 22, 2026 measured 127 shared tests on Ubuntu 26.04.1 x64. Each median covers 21 processes
from startup through exit, including discovery and reporting. NextUnit was built from the PR
checkout. The assembly version identifies the build and does not imply a NuGet package measurement.

| Framework | Version | Framework-dependent median | Native AOT median |
| --------- | ------- | -------------------------: | ----------------: |
| NextUnit | PR #335 checkout (4.1.0 assembly) | 390.84 ms | 15.32 ms |
| MSTest | 4.5.3 | 464.70 ms | — |
| TUnit | 1.95.9 | 480.28 ms | 20.67 ms |
| NUnit | 5.0.0 | 589.56 ms | — |
| xUnit | 4.0.4 | 666.32 ms | — |

A dash means the harness did not measure that configuration. This small suite is sensitive to startup
and runner load. See the [methodology and limitations](docs/PERFORMANCE.md),
[raw timings](tools/speed-comparison/results/runtime-comparison.json), and
[more recent runs](https://github.com/crane-valley/NextUnit/actions/workflows/speed-comparison.yml).

## Documentation

- [Getting Started](docs/GETTING_STARTED.md)
- [Migration from xUnit](docs/MIGRATION_FROM_XUNIT.md)
- [Migration from NUnit](docs/MIGRATION_FROM_NUNIT.md)
- [Migration from MSTest](docs/MIGRATION_FROM_MSTEST.md)
- [ASP.NET Core Testing](docs/ASPNETCORE_TESTING.md)
- [Best Practices](docs/BEST_PRACTICES.md)
- [Performance Analysis](docs/PERFORMANCE.md)
- [CI/CD Integration](docs/CI_CD_INTEGRATION.md)
- [Changelog](CHANGELOG.md)

### Sample Projects

- [Class Library Testing](samples/ClassLibrary.Sample.Tests/) - Business logic testing patterns
- [Console App Testing](samples/Console.Sample.Tests/) - CLI argument parsing, file processing
- [Framework Tests](samples/NextUnit.SampleTests/) - All NextUnit features demonstrated
- [Web API Testing](samples/WebApi.Sample.Tests/) - ASP.NET Core integration testing with `WebApplicationTest<T>`

## Security

[Report a vulnerability privately and review the security policy](SECURITY.md).

## Contributing

1. Open an issue to discuss your idea
2. Fork and create a feature branch
3. Write tests for your changes
4. Submit a PR

**Note**: English-only for code, comments, and documentation.

```bash
dotnet build --configuration Release
dotnet test --project samples/NextUnit.SampleTests/NextUnit.SampleTests.csproj
```

## License

[MIT License](LICENSE)

## Acknowledgments

Inspired by [TUnit](https://github.com/thomhurst/TUnit) (architecture),
[xUnit](https://github.com/xunit/xunit) (assertions), and NUnit/MSTest.
