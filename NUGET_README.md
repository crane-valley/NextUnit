# NextUnit - Modern Testing for .NET 10+

[![NuGet](https://img.shields.io/nuget/v/NextUnit.svg)](https://www.nuget.org/packages/NextUnit/)
[![License](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/crane-valley/NextUnit/blob/v4.1.0/LICENSE)

NextUnit is a .NET 10+ testing framework with a source-generated test registry and xUnit-style
assertions. Start with `NextUnit.Templates` for a new project or `NextUnit` for an existing one.

## Choose a package

| Package | When to use it |
| ------- | -------------- |
| **NextUnit** | Run tests with Microsoft.Testing.Platform, the generator, validation analyzers and TRX reporting |
| **NextUnit.Templates** | Create a test project with `dotnet new nextunit` |
| **NextUnit.AspNetCore** | Add [ASP.NET Core integration tests](https://github.com/crane-valley/NextUnit/blob/v4.1.0/docs/ASPNETCORE_TESTING.md) to a NextUnit project |
| **NextUnit.Core** | Reference the attributes, assertions and execution engine in a shared library |
| **NextUnit.Platform** | Integrate Microsoft.Testing.Platform directly |
| **NextUnit.Generator** | Generate the test registry when using individual packages |
| **NextUnit.TestAdapter** | Run tests with legacy VSTest and the generator |

## Quick Start

### New test project

```bash
dotnet new install NextUnit.Templates
dotnet new nextunit -n MyProject.Tests
dotnet run --project MyProject.Tests -- --minimum-expected-tests 1
```

Expect one passing test, `AddsTwoNumbers`. The minimum count makes an empty run fail.
See [Running tests](https://github.com/crane-valley/NextUnit/blob/v4.1.0/docs/GETTING_STARTED.md#running-tests)
for other ways to run the project.

### Existing test project

Add the package in the test project directory.

```bash
dotnet add package NextUnit
```

The `NextUnit` meta-package includes the following components.

- NextUnit.Core - Attributes, assertions, execution engine
- NextUnit.Platform - Microsoft.Testing.Platform integration
- NextUnit.Generator - Source generator for zero-reflection discovery
- NextUnit.Analyzers - Compile-time validation bundled in `NextUnit`
- Microsoft.Testing.Platform.MSBuild - `dotnet test`, `dotnet run`, and IDE entry point generation
- Microsoft.Testing.Extensions.TrxReport - reporter for the optional `--report-trx` flag

### Configure Your Test Project

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="NextUnit" Version="4.1.0" />
  </ItemGroup>
</Project>
```

**Note**: No `OutputType=Exe`, `Program.cs`, or separate analyzer reference is needed. The package
configures Microsoft.Testing.Platform and registers NextUnit automatically.

When migrating from individual packages, remove the standalone `NextUnit.Generator` reference.
Only `NextUnit` supplies the validation analyzers. Referencing a test project
does not make the referencing project a test application. Reference `NextUnit` directly there
or set `NextUnitEnableTestProject` to `true` to opt in.

For legacy VSTest, use `Microsoft.NET.Test.Sdk`, `NextUnit.TestAdapter`, and `NextUnit.Generator`
together with the VSTest runner. Match the two NextUnit versions. The adapter reads the
registry emitted by the generator.

### Write Your First Test

```csharp
using NextUnit;

public class CalculatorTests
{
    [Test]
    public void Add_TwoNumbers_ReturnsSum()
    {
        var result = 2 + 2;
        Assert.Equal(4, result);
    }

    [Test]
    [Arguments(1, 2, 3)]
    [Arguments(5, 5, 10)]
    public void Add_Parameterized(int a, int b, int expected)
    {
        Assert.Equal(expected, a + b);
    }
}
```

### Checking text

`Assert.Contains("Order", summary)` checks for a substring.
`Assert.DoesNotContainSubstring("internal:", preview)` checks that it is absent. Both checks
are ordinal and case-sensitive. A null actual string fails either check.
`Assert.DoesNotContain` checks collection elements.

NextUnit 4.1.0 has no `DoesNotContainSubstring` method. For a non-null string in that version,
use `Assert.False(preview.Contains("internal:", StringComparison.Ordinal))`.

### Run Tests

From the parent directory of `MyProject.Tests`, run the project.

```bash
dotnet run --project MyProject.Tests -- --minimum-expected-tests 1
```

The `global.json` runner setting requires the .NET 10 SDK or later.
If `dotnet test` reports that the VSTest target is no longer supported, the command above runs
the generated project directly. To use `dotnet test` when all affected projects support
Microsoft.Testing.Platform, merge this setting into the repository's `global.json`. Preserve
any existing SDK settings.

```json
{
  "test": {
    "runner": "Microsoft.Testing.Platform"
  }
}
```

## Key Features

- **Zero-reflection execution** - Fast test discovery via source generators
- **Rich assertions** - Collections, strings, numerics, reference identity, and tolerance comparisons
- **Async tests** - Tests and hooks accept `Task`, `Task<T>`, `ValueTask`, and `ValueTask<T>` without nested tasks
- **Test artifacts** - Attach screenshots, logs, videos to test results
- **Async data sources** - `[TestData]` accepts `IAsyncEnumerable<T>` and task-wrapped collection members
- **Deferred data sources** - opt a very large `[TestData]` source out of discovery-time enumeration
- **Combined data sources** - `[Values]`, `[ValuesFromMember]`, `[ValuesFrom<T>]` with Cartesian product
- **Matrix data source** - `[Matrix]` for Cartesian product test generation
- **Class data source** - `[ClassDataSource<T>]` with shared instance support
- **Typed data rows** - Per-row display names, categories, tags, and skip reasons
- **Explicit tests** - `[Explicit]` to exclude from default runs
- **Roslyn analyzers** - Compile-time validation of test code
- **Multi-scope lifecycle** - Test, Class, Assembly, Session scopes; Test and Class hooks are inherited
- **Parallel control** - `[ParallelLimit]`, `[NotInParallel("key")]`, `[ParallelGroup("name")]`
- **Execution priority** - `[ExecutionPriority(N)]` for controlling test order
- **Test dependencies** - `[DependsOn]` with `ProceedOnFailure` option
- **Native AOT compatible** - Full trim and AOT support

## Documentation

- **[Getting Started Guide](https://github.com/crane-valley/NextUnit/blob/v4.1.0/docs/GETTING_STARTED.md)**
- **[Migration from xUnit](https://github.com/crane-valley/NextUnit/blob/v4.1.0/docs/MIGRATION_FROM_XUNIT.md)**
- **[Migration from NUnit](https://github.com/crane-valley/NextUnit/blob/v4.1.0/docs/MIGRATION_FROM_NUNIT.md)**
- **[Migration from MSTest](https://github.com/crane-valley/NextUnit/blob/v4.1.0/docs/MIGRATION_FROM_MSTEST.md)**
- **[Best Practices](https://github.com/crane-valley/NextUnit/blob/v4.1.0/docs/BEST_PRACTICES.md)**
- **[Performance methodology and results](https://github.com/crane-valley/NextUnit/blob/v4.1.0/docs/PERFORMANCE.md)**
- **[ASP.NET Core Testing](https://github.com/crane-valley/NextUnit/blob/v4.1.0/docs/ASPNETCORE_TESTING.md)**
- **[CI/CD Integration](https://github.com/crane-valley/NextUnit/blob/v4.1.0/docs/CI_CD_INTEGRATION.md)**
- **[Changelog](https://github.com/crane-valley/NextUnit/blob/v4.1.0/CHANGELOG.md)**
- **[Sample projects](https://github.com/crane-valley/NextUnit/tree/v4.1.0/samples)**

## What's Different from xUnit?

| Feature | xUnit | NextUnit |
| ------- | ----- | -------- |
| Test Attribute | `[Fact]` | `[Test]` |
| Parameterized | `[Theory]` + `[InlineData]` | `[Test]` + `[Arguments]` |
| Discovery | Reflection or source generation in AOT mode | Generated registry |
| Parallelism | [Test collections and runner settings](https://xunit.net/docs/running-tests-in-parallel) | `[ParallelLimit]`, `[NotInParallel]`, `[ParallelGroup]` |
| Lifecycle | Constructors, fixtures, `IDisposable`, `IAsyncLifetime` | Scoped `[Before]` and `[After]` hooks |
| Native AOT | [C# AOT packages from version 4.0](https://xunit.net/docs/getting-started/v3/native-aot) | Supported by the standard package |

## Contributing

[Report a vulnerability privately](https://github.com/crane-valley/NextUnit/security/advisories/new).
See our [Contributing Guide](https://github.com/crane-valley/NextUnit/tree/v4.1.0#contributing).

## License

[MIT License](https://github.com/crane-valley/NextUnit/blob/v4.1.0/LICENSE)

## Acknowledgments

Inspired by:

- **TUnit** - Modern architecture, source generators
- **xUnit** - Ergonomic assertions, proven patterns
- **NUnit/MSTest** - Battle-tested reliability

---

Built with love for .NET 10+ developers who want modern performance with familiar syntax.
