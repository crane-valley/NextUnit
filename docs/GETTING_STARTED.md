# Getting Started with NextUnit

Welcome to NextUnit! This guide will help you get up and running with NextUnit in minutes.

This guide, like the rest of the documentation on `main`, describes NextUnit as it stands there while
pinning the latest released version, so between releases it can mention an API the pinned version
does not ship yet; to read it as it stood for an earlier release, check out that release's git tag.

## What is NextUnit?

NextUnit is a modern, high-performance test framework for .NET that combines:

- **Zero-reflection test execution** via source generators
- **xUnit-style assertions** (familiar `Assert.Equal`, `Assert.True`, etc.)
- **Fine-grained parallel execution** with `[ParallelLimit]` and `[NotInParallel]`
- **Multi-scope lifecycle** (Test, Class, Assembly scopes)
- **Native AOT compatibility** for maximum performance

## Installation

### Prerequisites

Install the .NET 10 SDK or later. You can run these steps from a terminal.
If you prefer an IDE, you can use Visual Studio 2026 or VS Code with C# Dev Kit.

### Create a New Test Project

If you use Central Package Management, add a `PackageVersion` for `NextUnit` to
`Directory.Packages.props` before creating the project. The template uses that version when
`ManagePackageVersionsCentrally` is enabled. Otherwise it pins the package version in the project.

```bash
# Install the template package once per machine
dotnet new install NextUnit.Templates

# Create a test project with one passing example test
dotnet new nextunit -n MyProject.Tests
cd MyProject.Tests
dotnet run -- --minimum-expected-tests 1
```

Expect one passing test, `AddsTwoNumbers`. The minimum count prevents a run with no tests from
looking successful. If you tried `dotnet test` and saw a VSTest error, use the last command above
or [configure the test runner](#using-dotnet-test) for the repository.

To save a [browser report or JSON summary](TEST_REPORTS.md), add
`--nextunit-html run.html` or `--nextunit-json run.json` after the `--` separator. Use new file
names for each run.

To try the failure output, change the expected value in `UnitTest1.cs` from `4` to `5` and run the
last command again. The message should identify the expected value (5), the actual value (4),
and the failing line. Restore `4` and [rerun the case](#discover-tests-and-rerun-a-single-case).

`dotnet new nextunit` produces the project described below, so you can skip straight to
[Writing Your First Test](#writing-your-first-test). To use `dotnet test` in a new standalone
project, see the [template option](#standalone-project-with-dotnet-test). For an existing class
library, continue with [Add NextUnit Packages](#add-nextunit-packages).

### Standalone project with dotnet test

Add `--use-mtp` when creating a **standalone** project
with a .NET 10 or later SDK. Run the commands from a new directory outside a repository
that manages SDK versions centrally.

```sh
dotnet --version
dotnet new nextunit --name Checkout.Tests --use-mtp
cd Checkout.Tests
dotnet --version
dotnet test --minimum-expected-tests 1
```

Expect one passing test named `AddsTwoNumbers`. Compare the SDK versions before and after creation.
The .NET CLI template records the SDK running `dotnet new` as `sdk.version` in the generated
`global.json` alongside the Microsoft.Testing.Platform runner. For example, creating the project
with SDK 10 on a machine that also has SDK 11 keeps the project on SDK 10. The local
`rollForward` policy is `feature`, so a newer patch or the next available feature band
within the same major and minor can be selected.

Run `dotnet test` **inside** the generated directory. The local file takes precedence there.
It does not copy parent settings such as `rollForward`, `allowPrerelease` or custom SDK paths.
On another machine, install a compatible SDK or review the
[SDK selection rules](https://learn.microsoft.com/en-us/dotnet/core/tools/global-json).
If the host supplies no recognizable SDK version of 10 or later, the file selects only the runner.

For an existing repository use the default template. It leaves the parent configuration
intact and creates no local `global.json`. Review the repository's runner settings before
changing them. Use `dotnet run -- --minimum-expected-tests 1` without changing the SDK
configuration.

#### A test passes in the project but fails from its parent

The .NET CLI selects the SDK and test runner from your **working directory**. Passing a
project path does not switch to the project's `global.json`. Compare `dotnet --version`
in both directories, then check the nearest `global.json` in each directory or its ancestors.
The SDK versions can match while the runners differ. With SDK 11 or later, check
`DOTNET_TEST_RUNNER` too. It can override the runner in `global.json`.

If the parent uses VSTest, run the standalone example from that directory without
changing either configuration. Expect one passing test.

```sh
dotnet run --project "Checkout.Tests/Checkout.Tests.csproj" -- --minimum-expected-tests 1
```

If you added multiple target frameworks, choose one by adding `--framework net10.0`
to the `dotnet run` command before the `--` separator. If the parent SDK cannot build
the project, change to `Checkout.Tests` and use the
[standalone commands](#standalone-project-with-dotnet-test).

Both template variants enable `NEXTUNIT-RUNNER`.
When `dotnet test` selects VSTest for a single-target project, the warning shows a
`dotnet run` command before the error. Set `NextUnitShowRunnerHint` to `false` to
suppress it. MSBuild can show the warning as an error when warnings are treated as errors.

If the SDK rejects `dotnet test --project` with `MSB1001`, NextUnit has not loaded yet.
Use the same `dotnet run` command above. You can also find this advice in
`dotnet new nextunit --help` before creating a project.

To use `dotnet test` from the parent, first check that all affected projects support
Microsoft.Testing.Platform. Merge the [runner setting](#using-dotnet-test) into the active
`global.json`, preserving the SDK settings. If none applies, create one in the parent. Then run
`dotnet test --project Checkout.Tests/Checkout.Tests.csproj --minimum-expected-tests 1`.
For migrations, the template enables [NU0025](#collection-assertions) to catch reference
comparisons on arrays and lists. Review these warnings before trusting a passing suite.

### Manual project setup

To create a test project without the template, start with a class library.

```bash
# Create a new class library
dotnet new classlib -n MyProject.Tests -f net10.0

# Navigate to the project directory
cd MyProject.Tests
```

### Add NextUnit Packages

```bash
# Add the complete NextUnit package
dotnet add package NextUnit
```

When moving existing tests, enable [NU0025](#collection-assertions) in `.editorconfig`
and review calls to `Assert.NotEqual` on arrays and lists. Use `Assert.NotSequenceEqual`
for ordered content changes. If an exception must match exactly, use
[`ThrowsExactly` or `ThrowsExactlyAsync`](#exception-assertions).

### Configure Your Project

Update your `.csproj` file:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="NextUnit" Version="4.4.0" />
  </ItemGroup>
</Project>
```

**Note**: The `NextUnit` meta-package automatically includes all required dependencies
(runtime, platform integration, source generator, analyzers, and the TRX reporter).
Check [TRX compatibility](CI_CD_INTEGRATION.md#trx-reports) before enabling reports.
No `OutputType=Exe`, `Program.cs`, or separate analyzer reference is needed.

### Optional standalone executable

Use the single `NextUnit` reference above for the analyzers and TRX output. If you only need
a test executable, this smaller project uses five resolved packages on `net10.0` and omits
the NextUnit analyzers, the TRX reporter and the testing platform MSBuild package.
Keep the two NextUnit versions in sync. The generator creates the entry point.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="NextUnit.Platform" Version="4.4.0" />
    <PackageReference Include="NextUnit.Generator" Version="4.4.0" PrivateAssets="all" />
  </ItemGroup>
</Project>
```

Add the [first test](#writing-your-first-test), then run `dotnet run -- --minimum-expected-tests 1`.
The `dotnet test` runner setting in `global.json` applies to every project using that file.
If they all use Microsoft.Testing.Platform, merge this setting into `global.json`.

```json
{
  "test": { "runner": "Microsoft.Testing.Platform" }
}
```

With this setting, run `dotnet test --project MyProject.Tests.csproj --minimum-expected-tests 1`.
On 4.1.0, the default VSTest runner can exit successfully without running any standalone tests.
Starting in 4.2.0, the standalone generator reports this configuration error for
executables that directly reference `NextUnit.Platform` with no `IsTestProject` setting. Keep using the
[VSTest adapter setup](../README.md#individual-packages-and-legacy-vstest) for projects that require VSTest.

For a solution that uses VSTest and runs this executable separately, set
`<IsTestProject>false</IsTestProject>` in the standalone project only. This intentionally excludes
it from VSTest. Keep a separate `dotnet run --project MyProject.Tests.csproj -- --minimum-expected-tests 1`
step in CI so its tests still run.

## Writing Your First Test

Create a new file `CalculatorTests.cs`:

```csharp
using NextUnit;

namespace MyProject.Tests;

public class CalculatorTests
{
    [Test]
    public void Add_TwoNumbers_ReturnsSum()
    {
        var result = 2 + 2;
        Assert.Equal(4, result);
    }

    [Test]
    public void Divide_ByZero_ThrowsException()
    {
        int divisor = 0;
        Assert.Throws<DivideByZeroException>(() => { _ = 10 / divisor; });
    }

    [Test]
    [Arguments(1, 2, 3)]
    [Arguments(5, 5, 10)]
    [Arguments(10, -5, 5)]
    public void Add_ParameterizedTests(int a, int b, int expected)
    {
        var result = a + b;
        Assert.Equal(expected, result);
    }
}
```

For `[Arguments]` and `[Matrix]` tests, leave a trailing `CancellationToken` out of the data.
NextUnit supplies it when the test runs. `[Arguments(null)]` passes one null argument.
In 4.2.0 and earlier, write `[Arguments((object?)null)]`.

Use `[DisplayName("Item {0}")]` to include the first argument in the test name.
Braces in an argument stay literal for `[Arguments]` and
`[Matrix]`, matching runtime data rows. For example, the value `"row {1}"` produces
`Item "row {1}"`. Use a fixed display name to leave arguments out of the name.

Each overload needs distinct case IDs. Two `[Arguments]` overloads that both produce
`Method[0]` trigger `NEXTUNIT018`. Rename one method or consolidate the rows on a single test.
Use a positive count for `[Repeat]`. The analyzer reports `NU0023` for zero or negative counts.

### Independent data by key

Use `[KeyedData]` when each case can load its own input. Choose a short,
public label for each case. The key becomes part of its UID and is visible in logs, reports and
the [optional test index](TEST_INDEX.md). Keep secrets and customer data out of keys.

For example, put two nonempty JSON files, `Fixtures/us.json` and `Fixtures/jp.json`, in your
test project's working directory. Read the file inside the test so discovery needs only the keys.

```csharp
using NextUnit;

namespace Shop.Tests;

public class PricingTests
{
    [Test, KeyedData("us"), KeyedData("jp")]
    public async Task PriceAsync(string key, CancellationToken token)
    {
        var json = await File.ReadAllTextAsync(Path.Combine("Fixtures", key + ".json"), token);
        Assert.False(string.IsNullOrWhiteSpace(json));
    }
}
```

After building the standalone test project, run just the US case from that directory.

```shell
dotnet run --no-build -- --filter-uid 'Shop.Tests.PricingTests.PriceAsync[key-us]' --minimum-expected-tests 1
```

Reordering the attributes keeps the same UIDs. Renaming a key changes its UID.
`[Repeat(1)]` appends `#0` as usual. Each attempt loads its own input, including retries.
A failed load fails the test. Existing `[TestData]` and other runtime providers keep their usual
discovery behavior, even when the filter selects a keyed case.

- Use 1 to 64 ASCII letters, digits, hyphens or underscores. Keys are case-sensitive (`NEXTUNIT020`).
- Use each key once per method and keep UIDs unique across overloads (`NEXTUNIT018`).
- Take one `string` and an optional trailing `CancellationToken`, both by value.
  Use no other data source on the method or its parameters (`NEXTUNIT021`).

### Typed Data Rows

Use `TestDataRow<T>` when individual rows need their own display name, filtering metadata, or skip
reason. Tuple data is expanded across the test method parameters without changing the method
signature:

```csharp
public static IEnumerable<TestDataRow<(int A, int B, int Expected)>> AdditionRows()
{
    yield return new(
        (2, 3, 5),
        displayName: "adds positive values",
        categories: ["Arithmetic"],
        tags: ["Smoke"]);
    yield return new(
        (1, -1, 0),
        displayName: "adds mixed-sign values",
        skipReason: "Tracked issue");
}

[Test]
[TestData(nameof(AdditionRows))]
public void Add_TypedRows(int a, int b, int expected)
{
    Assert.Equal(expected, a + b);
}
```

`TestDataRow<T>` works with both `[TestData]` members and `[ClassDataSource<T>]` enumerables.
A row display name and skip reason apply only to that generated test case. Tuples and values
assignable to `object[]` expand across parameters. Other values, including `null`, remain a single
argument.

When a row supplies categories, NextUnit combines method, class and row categories in that order.
It keeps the first occurrence of each value. Matching is ordinal and case-sensitive, so
`Fast` and `fast` remain distinct. A row without categories leaves the test's categories intact,
including duplicates. Tags follow the same rule independently. This also applies to
[`TestDataReference<T>`](#load-only-selected-values).

Eager data sources are enumerated before filters are evaluated against row metadata, so a provider
can run even when none of its rows are selected. For `[TestData]`, use `DeferredEnumeration = true`
when selection should apply to the source as a whole. Filters select tests; they do not sandbox the
test assembly.

A source type may offer more than one row type, for instance by implementing both
`IEnumerable<object[]>` and `IEnumerable<TestDataRow<T>>`. Build-time row validation reads it through
the `TestDataRow<T>` arm, because that is the more specific contract: it carries each row's metadata
as well as its values. `TestDataReference<T>` has the same priority as
`TestDataRow<T>`. Ties use the first fully qualified type name in ordinal order. The rule depends only on the
types themselves, so the row type a source is checked against does not change between builds. The
selection governs what `NU0009` validates, and since 4.0.0 it governs what the run reads as well: the
generated provider names the selected row type, so a source with several arms yields the rows that
were checked rather than the rows of whichever arm the non-generic `IEnumerable` happened to reach.
Synchronous members, task-wrapped members, and `[ClassDataSource<T>]` are all bound this way, and for
those three the name is withheld, leaving the older read in place, where the generated file cannot
spell the row type -- one reached through an `extern alias`, or retired with
`[Obsolete(..., error: true)]`. A multi-arm `IAsyncEnumerable<T>` source has no such fallback,
because the adapter call has nothing else to infer the row type from: the name is always emitted, and
an unwritable one fails the build rather than reading the unchecked arm. A source that offers one row
type is still the simplest thing to write.

### Load only selected values

Return `TestDataReference<T>` when listing rows is cheap and
reading the inputs is expensive. Each reference supplies public metadata and a typed loader.
Discovery reads the index, checks all keys and counts all repeats toward the source limit.
Listing tests and filtering by public metadata need no calls to the loader. Expose the typed
sequence directly on a public or accessible internal member. Private reference sources cannot
use the reflection fallback. If the generated reader needs to name an inaccessible reference type
(for example, a type hidden behind an `extern alias`), the build fails with `NEXTUNIT016`
to prevent an untyped enumerator from fetching values during discovery.

```csharp
using NextUnit;

public sealed class Prices
{
    public static IEnumerable<TestDataReference<int>> Cases()
    {
        yield return new("small", "v1", ReadAsync, categories: ["Smoke"]);
        yield return new("large", "v3", ReadAsync, displayName: "Bulk order");
    }

    private static ValueTask<TestDataValue<int>?> ReadAsync(
        string key, string version, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        TestDataValue<int>? row = (key, version) switch
        {
            ("small", "v1") => new("small", "v1", 120),
            ("large", "v3") => new("large", "v3", 900),
            _ => null
        };
        return ValueTask.FromResult(row);
    }

    [Test, TestData(nameof(Cases))]
    public void Positive(int price) => Assert.True(price > 0);
}
```

```sh
dotnet run --no-build -- --nextunit-replay 'Prices.Positive:Prices.Cases[ref-large.v3]'
```

The UID pins both key and version. Each uses 1 to 64 ASCII letters, digits, underscores or
hyphens. Comparisons are case-sensitive. Keys must be unique within a source, even across
versions and ordinary keyed rows. Change the version whenever the meaning of a row changes.
Switching an existing row to a reference changes its UID. Rediscover before saving a new selection.
If VSTest cannot find a selected versioned UID, it fails that selection and reports the other
matching tests in the same assembly as skipped. It does not retry with a different version.

Have the store authorize the read and return the **actual** key and version alongside the value.
Echoing the requested identity would hide stale or misdirected reads. A null result means the
row is missing. A matching `TestDataValue<string?>` containing null is a valid row. Keep keys,
versions, names, labels and skip reasons public. Avoid putting private inputs in exceptions.

NextUnit loads selected, statically runnable references in sequence before assembly setup or
any test body. Microsoft.Testing.Platform session setup can already have run. Missing data,
different keys or versions, and loader failures stop that run request. NextUnit reports the
error and skips the remaining tests, including any whose inputs were already read. It never
substitutes the latest version or expands a stale reference into a whole deferred group.
Runtime skips and unsatisfied dependencies can still prevent a loaded value from being used.

Loaders receive the run token and must remain usable after the index enumerator is disposed.
Honor cancellation and set a storage timeout. The test timeout and retry policy cover the test
attempt, outside the load step. A reference object is read once per run request. Repeats and
retries share its value, so use immutable or thread-safe inputs. A later run reads it again.

Use a public display name (the key by default) for name filters. For names computed from
the input, keep using `TestDataRow<T>`. It is also a good fit for cheap rows and full runs,
where an index adds a read and the selected inputs must still fit in memory. Existing row
types and UIDs are unchanged. `DeferredEnumeration = true` still selects the whole group.
See the [async, task-wrapped and class source examples](../samples/NextUnit.SampleTests/ReferenceDataSourceTests.cs).

### Data source member accessibility

A `[TestData]` or `[ValuesFromMember]` member must be reachable from the generated test registry,
which is compiled into your test assembly. `public` and `internal` members qualify, as do members of
`internal` types. A `private`, `protected`, or `private protected` member does not, nor does a
property whose getter is not accessible or which has no getter, nor a member of a type nested in a
private or protected scope; those are reported at build time as `NU0020`. `internal` is enough for a
member of the test assembly itself, or of an assembly that grants it `InternalsVisibleTo`; a member
of any other referenced assembly has to be `public`.

The same reach decides `[ClassDataSource<T>]` and `[ValuesFrom<T>]`, which are reported separately as
`NU0022` because the type is judged rather than a member: the registry emits `typeof(T)` and `new T()`
for them. The trap is that C# accepts more at the attribute than the registry can name. A `private` or
`protected` nested source satisfies the `IEnumerable` and `new()` constraints where you write the
attribute, and a `protected` source declared on a base class is in scope in your derived test class,
but neither can be named from the registry. Widen the source type to `public` or `internal`, and with
it every type it is nested in and every type argument it names -- a `public Rows<Secret>` is no more
nameable than `Secret` is.

One shape is exempt from both rules. A method-level `[ClassDataSource<T>]` or `[TestData]` on a test
whose parameters carry their own `[Values]`, `[ValuesFromMember]`, or `[ValuesFrom<T>]` expands
nothing -- the parameter-level sources win, which is what `NEXTUNIT010` warns about -- so nothing
about the source reaches the registry: no `typeof(T)`, no `new T()`, no descriptor, no member access,
and no trimming root. Widening the source would change no generated code, so neither `NU0022` nor
`NU0020` says anything about it. Remove the parameter-level sources to put the method-level one back
in play and the rules apply again. A parameter's own `[ValuesFromMember]` or `[ValuesFrom<T>]` is what
the registry does expand, and is reported as before.

### Async Data Rows

A `[TestData]` member can produce its rows asynchronously. Three shapes are supported:
`IAsyncEnumerable<T>`, `Task<TCollection>`, and `ValueTask<TCollection>`, where `TCollection` is any
enumerable. Rows may be typed exactly as they are for a synchronous member, `TestDataRow<T>`
included.

An `IAsyncEnumerable<T>` member may take a single `CancellationToken` parameter. NextUnit passes
whichever token governs the enumeration -- the discovery token here, or the run token for a deferred
source -- so a source that waits on I/O can be interrupted instead of stalling the run:

```csharp
public static async IAsyncEnumerable<object[]> StreamedRows(
    [EnumeratorCancellation] CancellationToken cancellationToken)
{
    await using var reader = OpenFixtureStream();
    await foreach (var line in reader.ReadLinesAsync(cancellationToken))
    {
        yield return Parse(line);
    }
}

[Test]
[TestData(nameof(StreamedRows))]
public void Add_FromAsyncSource(int a, int b, int expected)
{
    Assert.Equal(expected, a + b);
}
```

A member that fetches everything at once returns the collection wrapped in a task instead:

```csharp
public static async Task<IEnumerable<object[]>> LoadRowsAsync()
{
    var payload = await httpClient.GetFromJsonAsync<Row[]>("fixtures.json");
    return payload!.Select(row => new object[] { row.A, row.B, row.Expected });
}
```

Rows are enumerated once during discovery, exactly as synchronous rows are, so every row stays an
individually selectable and filterable test case in the IDE and on the command line. The source
generator binds the member statically, so async sources need no runtime reflection and remain
trimming- and Native AOT-compatible.

The awaited value has to be a collection of rows. A member returning bare `Task`, or a task wrapping
something that is not enumerable such as `Task<int>`, cannot supply rows and is reported at build
time as `NU0014`.

The token parameter is only meaningful for a source NextUnit reads asynchronously. A type that
implements `IEnumerable`, generic or not, as well as `IAsyncEnumerable<T>` is read synchronously, so
that a type which meant `IEnumerable` before async sources existed keeps meaning it, and the
synchronous read has no token to pass. A member returning such a type and taking a
`CancellationToken` binds to nothing, and is reported at build time as `NU0021`. Drop the parameter,
or return a type that implements only `IAsyncEnumerable<T>`.

A data source must not block synchronously. Cancellation is honored at every genuine await point, so
a source that awaits its I/O can always be interrupted. Code that blocks the calling thread cannot
be: `Task.Wait()`, `.Result`, a lock held across a slow call, or a lazy sequence whose `MoveNext`
blocks will stall whichever phase is enumerating the source -- discovery, or the run itself for a
deferred source -- until it returns, and no cancellation token can shorten that. This is not
specific to async sources -- an ordinary `IEnumerable<T>` member that blocks behaves the same way --
but it is worth stating plainly, because an `async` signature can otherwise suggest a guarantee the
runtime cannot make. Await instead of blocking, and observe the token you are given.

### Deferred Data Rows

Eager enumeration is the default and stays the default. Every `[TestData]` member is read once during
discovery, which is what makes each row an individually selectable, filterable test case. For a
source large or slow enough that reading it at startup is itself the problem, set
`DeferredEnumeration = true` to move the enumeration to execution time:

```csharp
public static IEnumerable<object[]> EveryRowInTheFixtureFile()
{
    foreach (var line in File.ReadLines("ten-thousand-rows.csv"))
    {
        yield return Parse(line);
    }
}

[Test]
[TestData(nameof(EveryRowInTheFixtureFile), DeferredEnumeration = true)]
public void Validate(int input, int expected)
{
    Assert.Equal(expected, Transform(input));
}
```

Discovery then reports one placeholder test named after the source -- `Validate (deferred data
source: EveryRowInTheFixtureFile)` -- instead of one test per row, and the member is not called at
all. The rows become individual test results when the run reaches the placeholder. Deferral is
independent of row shape: a deferred `IAsyncEnumerable<T>` member enumerates during execution and
receives the run cancellation token rather than the discovery one.

#### The selection and filtering tradeoff

Nothing but the placeholder exists until the run starts, so a deferred source is selected, filtered,
and skipped as one unit:

- Row-level display names, categories, and tags cannot be filtered on, because they do not exist yet
  when the filter is evaluated. Filters still apply to the group through the test method's own name,
  categories, and tags, so `--test-name "Validate*"` runs the whole source.
- An IDE cannot run a single row of a deferred source. Selecting the placeholder runs every row.
- `--list-tests` reports one entry for the source rather than one per row, and cannot report a row
  count.
- A skipped test does not enumerate its source at all; the skip is reported once, on the placeholder.

A filter is deliberately never allowed to re-enable eager enumeration behind your back. Doing so
would restore the exact startup cost the option exists to remove, and would restore it precisely when
you were trying to narrow the run. If you want per-row selection, use eager enumeration -- that is
what it is for.

What does not change is the rows themselves. Once expanded they are ordinary test cases, so retry,
timeout, parallelism, dependencies, priority, and typed `TestDataRow<T>` metadata behave exactly as
they do for an eager source. A source that throws is reported as an error on the placeholder, and the
rest of the run continues rather than the whole assembly failing.

What does change, besides the timing, is where the read sits in the lifecycle. An eager source is
read while the test list is built, before any hook runs. A deferred source is read at the start of the
run: under Microsoft.Testing.Platform that is after session-scoped setup and before assembly-, class-,
and test-scoped hooks, and under the VSTest adapter, which has no session scope, nothing has run
either. A deferred source is also not read at all when a session setup hook requested a skip, or when
the test itself is skipped. Do not write a data source that depends on lifecycle state; the ordering
differs between the two modes and is not a contract to build on.

Cancellation can finish a request while an asynchronous provider is still unwinding. In particular,
a deferred provider's pending read or `DisposeAsync` may finish after `[After(LifecycleScope.Session)]`.
Keep the provider's resources local to the provider. Pass the cancellation token to I/O, check it
again after an await that cannot be interrupted, and avoid accessing session state in cleanup:

```csharp
public static async IAsyncEnumerable<object[]> ReadRows(
    [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
{
    using var reader = File.OpenText("cases.txt");
    while (await reader.ReadLineAsync(cancellationToken) is { } line)
    {
        cancellationToken.ThrowIfCancellationRequested();
        yield return [line];
    }
}
```

### Data source ownership

NextUnit disposes the instances it constructs for `[ClassDataSource]` and `[ValuesFrom]`, including
the default `SharedType.None`. This happens after session hooks under Microsoft.Testing.Platform
and at the end of each discovery or run under VSTest. A row can borrow resources from the source.
Leave those resources for the source to release. If the source returns itself as its enumerator,
it stays alive until the same boundary. Shared sources must support repeated reads.

Automatic display names preview arrays and common built-in collections such as lists, queues,
sets and dictionaries. For arbitrary sequences, the automatic name uses a type label to avoid
consuming data before the test. Supply a row name to identify individual streams.

## Running Tests

### Command Line

```bash
# Run this test project without repository-level configuration
dotnet run

# Run with no build
dotnet run --no-build

# Run the tests of one class
dotnet run -- --test-class CalculatorTests

# Run specific tests
dotnet run -- --test-name "Add_*"
```

`--test-class` matches the class name or the full name with its namespace, so `"MyApp.Orders.*"`
selects a whole namespace. Write a nested class as `Outer.Inner`. An inherited test belongs to the class
that runs it. Without another include filter, NextUnit does not read data sources of other classes.

`--test-name` matches the test's display name, which defaults to the method name. The class name is
not part of it. Include filters combine with OR, so adding `--test-name` to `--test-class` selects more
tests, not fewer.

Wildcards match the entire name, including line breaks. `*` matches any number of
characters and `?` matches one. Name matching is case-insensitive and independent of the
runner's culture. Use `--test-name-regex` for a regular expression. Each match has a two-second
timeout. A timeout stops filtering with an error.

`NEXTUNIT_TEST_NAME_REGEX` accepts comma-separated patterns. Commas inside quantifiers, character
classes or groups stay in the pattern. For instance, `^Case[0-9]{2,3}$,^Smoke$` selects `Case12`,
`Case123` and `Smoke`. Escape a literal comma at the top level as `\,`. Each CLI argument is a
single pattern and takes precedence over the environment setting. In regex `(?x)` mode, a line comment
starting with `#` includes any commas through the next newline or the end of the setting.

### Using dotnet test

If the SDK reports `Testing with VSTest target is no longer supported`, run
`dotnet run -- --minimum-expected-tests 1` from the generated project directory.
This works without changing the test runner for other projects.

The `global.json` runner setting requires the .NET 10 SDK or later. Check the selected SDK
with `dotnet --version` from the project directory.

When all projects using the same `global.json` support Microsoft.Testing.Platform, merge the
`test` setting below into that file. Keep existing settings such as `sdk.version`. If you have
no `global.json`, create one at the repository root with this content.

```json
{
  "test": {
    "runner": "Microsoft.Testing.Platform"
  }
}
```

Run `dotnet test` from the solution directory. To check the new project alone, run
`dotnet test --project MyProject.Tests.csproj --minimum-expected-tests 1` in its directory.

### Replay a stable row after reordering data

A member or class data source can give a `TestDataRow<T>` a public
`Key`. Choose a stable label that identifies the same logical input every time. Never put secrets
or customer data in a key. It appears in the UID even with structural diagnostics enabled.

```csharp
using NextUnit;

public class Orders
{
    public static IEnumerable<TestDataRow<int>> Cases()
    {
        yield return new TestDataRow<int>(120) { Key = "small" };
        yield return new TestDataRow<int>(240) { Key = "large" };
    }

    [Test, TestData(nameof(Cases))]
    public void Amount(int amount) => Assert.True(amount > 0);
}
```

```shell
dotnet run --no-build -- --nextunit-replay 'Orders.Amount:Orders.Cases[key-small]' --minimum-expected-tests 1
```

Reversing the two rows leaves that UID unchanged. Keys use 1 to 64 ASCII letters, digits,
underscores or hyphens and are case-sensitive. Duplicates within the same source fail discovery
(or execution for deferred data). Class sources that feed one descriptor share a key space.
Repeats add the usual `#0`, `#1` suffixes. Reusing a label for different data changes its meaning.

`--nextunit-replay` requires one matching plain test or keyed row, including `[KeyedData]`.
A missing, ambiguous, filtered, statically skipped, positional or deferred target fails selection.
It does not add prerequisites or override runtime skips. Use it instead of `--filter-uid` when
replaying a saved selection. For a worked example, see
[replaying a failure from JSON](TEST_REPORTS.md#replay-a-failure-from-json).

#### Replay all selected tests together

Use `--nextunit-replay-batch` when every selected test must run.
Pass each UID from [the current discovery list](TEST_INDEX.md#check-replay-safety-during-discovery)
as a separate argument. Choose entries with `replayable: true` from one test application.

```sh
dotnet run --no-build -- --nextunit-replay-batch 'Orders.Smoke' 'Orders.Amount:Orders.Cases[key-small]' --nextunit-json batch.json
```

A minimum test count alone cannot tell you which test ran. This mode checks every UID against
CLI and environment filters before session setup. A missing, duplicate, ambiguous, filtered,
statically skipped, positional or deferred target prevents all test bodies from running.
Local diagnostics identify up to three
problem arguments by number, starting at 1. Matching data providers can still run during validation.
Include any prerequisites in the same batch to pass validation. The usual scheduler determines
execution order. Use a single run request without `--filter-uid`, `--nextunit-replay`,
`--nextunit-allow-positional` or `--list-tests`. A host that supplies a narrower UID filter
in its run request is rejected before any test body runs, after session setup.

A runtime skip or a skip condition fails the batch even when the other tests pass. On cancellation the report
can be incomplete or absent. For automation, require exit code zero, a fresh report with
`completed: true` and exactly as many passes as requested UIDs. An assertion failure still
reports its original outcome. The batch never rolls back tests that already ran.

#### How replay reads data rows

Both replay options skip unrelated runtime data sources. A selected member or class source
still runs through the end, including row conversion, duplicate-key checks, cleanup and case
limits. Classes combined into one source share a key space. Keep providers independent and
put shared preparation in lifecycle hooks. Include prerequisites in the selection.

`--nextunit-replay` and `--nextunit-replay-batch` can avoid
building test cases for other rows and repetitions of the same source. This works with
synchronous and asynchronous `[TestData]` and with `[ClassDataSource<T>]`. For example, selecting
`Orders.Amount:Orders.Cases[key-small]#2` still reads all the rows and counts every repeat
toward the source limit, even if NextUnit only builds a test case for the third repeat of `small`.

By default, NextUnit preserves calls to custom display formatters, argument `ToString()` methods
and collection previews that can affect later rows. If your data and tests are independent of
these calls, add this setting to your test project to skip them for unselected rows.

```xml
<ItemGroup>
  <RuntimeHostConfigurationOption Include="NextUnit.SkipUnselectedRowFormatting" Value="true" />
</ItemGroup>
```

With this switch, a selected row can have a different name if a formatter, `ToString()` method
or collection preview depends on earlier calls. Skipped calls cannot throw or produce warnings.
Name filters (`--test-name`, `--test-name-regex` and their environment equivalents) always
keep full formatting in the selected sources. Custom category or tag lists may also require
full processing. The switch has no effect on ordinary discovery, `--filter-uid`, deferred
groups or VSTest. Use [shared diagnostics](#shared-diagnostics) to withhold report details.

#### Positional UID safety

Suppose row 2 fails for the input named `west`. After reordering, row 2 contains `east`.
`--filter-uid` can now report one passing test even though `west` is still broken.
A minimum count checks how many tests ran, not which input ran.

The MTP command line rejects a positional row in a UID
selection before running tests when you request `--nextunit-json`, `--nextunit-html` or
[shared diagnostics](#shared-diagnostics). Shared mode reports `NEXTUNIT-POSITIONAL-UID`
with recovery steps and no UID or input, even without a report. Other discovery errors
and warnings may still have their details withheld.
New project templates always enable this guard. For an existing project,
add the following to the test project to get the same behavior:

```xml
<ItemGroup>
  <RuntimeHostConfigurationOption Include="NextUnit.GuardPositionalUids" Value="true" />
</ItemGroup>
```

Without a report, shared diagnostics or the switch, existing projects retain positional
selection with a `NEXTUNIT-POSITIONAL-UID` warning.
The CLI filter applies to the session before setup. Listing tests and requests from IDEs
that do not pass a CLI filter are unchanged. Guarded selection still
allows plain tests, keyed rows and entire deferred groups. When you really want a position,
rediscover, confirm the data order and use `--nextunit-allow-positional` with `--filter-uid`.
If you cannot confirm the input, run the enclosing suite.

A single CLI `--filter-uid` can skip unrelated data providers
when the generated registry identifies one eligible plain test or inline keyed row before setup.
The UID must be unambiguous, with no prerequisites or static skip. This also works with
`dotnet test` using Microsoft.Testing.Platform. Do not depend on a provider running to prepare
an unrelated test.

Listing with `--list-tests`, request-only filters from IDEs, multiple or unknown UIDs, runtime rows,
deferred groups and `--nextunit-allow-positional` retain the usual provider order.
Use `--nextunit-replay-batch` when every selected UID must run.

If a host asks for more tests after a single CLI selection completes session setup, it can still discover
every eligible test. That later request loads the remaining providers **after** session setup.
If discovery then fails, the session fails and its report is incomplete.
If setup fails or skips the session, NextUnit reports the prepared selection without starting more providers.

To save the run summary, source locations and replay selectors for tools, use
[`--nextunit-json failures.json`](TEST_REPORTS.md) with a new file name.

### Discover tests and rerun a single case

For repeated UID lookups, a trusted build can export an
[optional static index](TEST_INDEX.md). It works without starting the test app and marks
runtime data sources as unresolved. The regular JSON listing below includes the runtime rows.

A console failure includes a `Test UID` when its test can be
selected individually. This works even if multiple rows share a display name. For a plain
test or keyed row, use `--nextunit-replay`. For a positional UID such as
`Shop.Tests.CheckoutTests.Discount[1]`, first list the tests in the same build and verify
the current input. Only then opt in to running the **current position**:

```shell
dotnet run --no-build -- --filter-uid 'Shop.Tests.CheckoutTests.Discount[1]' --nextunit-allow-positional --minimum-expected-tests 1
```

Copy just the UID as one argument. A `Deferred group UID (all rows)` selects the whole data
source, including repeats. Its individual results are not selectable. To choose
a test before it fails, use the JSON test list below.

Run this PowerShell example from the generated project directory. It selects `AddsTwoNumbers`
from the template. If you followed the [manual example](#writing-your-first-test), set
`$name` to `'Add_TwoNumbers_ReturnsSum'` instead. The lookup is case-sensitive and requires
one match. Build again before listing tests if you change the code.

```powershell
$name = 'AddsTwoNumbers'
dotnet build
if ($LASTEXITCODE) { throw "Build failed" }
$run = @('run', '--no-build', '--', '--progress', 'off', '--no-ansi')
$listing = dotnet @run --list-tests json
if ($LASTEXITCODE) { throw "Discovery failed" }
$cases = @(($listing | ConvertFrom-Json).tests | Where-Object displayName -ceq $name)
if ($cases.Count -ne 1 -or [string]::IsNullOrWhiteSpace($cases[0].uid)) {
    throw "Select exactly one case with a valid UID"
}
dotnet @run --filter-uid $cases[0].uid --minimum-expected-tests 1
if ($LASTEXITCODE) { throw "Rerun failed" }
```

For automation, save [replay metadata](TEST_INDEX.md#check-replay-safety-during-discovery)
with `--list-tests json --nextunit-list-json selection.json`.
Choose a new JSON file for each assembly and invocation.
Use `--nextunit-replay` for a single matching entry with `replayable: true`.
Read the UID from the current build and pass it as one argument.
Data row indices can change when you reorder a source. An unknown UID selects no tests and returns
exit code 8. Discovery can run eager data providers. A deferred source has one UID for the whole
group. Tests with hard dependencies also need their prerequisites selected.

SDK builds also include the method signature in `type`. For files
under the test project, `location.file` is relative to the project directory and uses forward
slashes. `location.lineStart` is the zero-based line containing the method name. Use the test
project directory as the base when opening a file. Only the JSON listing requests relative file
locations. IDE sessions and execution reports do not use them. Linked files outside the project omit
`location`. Consumers should tolerate missing fields, including when reading a 4.1.0 listing.

### Visual Studio

1. Build your project (Ctrl+Shift+B)
2. Open Test Explorer (Ctrl+E, T)
3. Click "Run All" or right-click specific tests

### VS Code

1. Install "C# Dev Kit" extension
2. Open Test Explorer (Testing icon in sidebar)
3. Click "Run All Tests" or run individual tests

## Common Assertions

NextUnit uses familiar assertion names. If you are moving from xUnit, check the
[comparison and exception rules](MIGRATION_FROM_XUNIT.md) before copying assertions.

### Basic Assertions

```csharp
Assert.True(condition);               // Verify condition is true
Assert.False(condition);              // Verify condition is false
Assert.Equal(expected, actual);       // Verify equality
Assert.NotEqual(notExpected, actual); // Verify inequality
Assert.Null(value);                   // Verify null
Assert.NotNull(value);                // Verify not null
```

Default equality failure messages use `<null>` to distinguish a null value from
an empty string. A custom failure message is displayed as supplied.

A bare `Assert.True` failure reports the two Boolean values. To explain the rule, supply a
short message such as `Assert.True(subtotal >= minimum, "The order must meet the coupon minimum.")`.
Leave sensitive values out of custom messages. Prefer `Assert.Contains("Order", summary)`
for a positive substring check when it is safe to show the text in a failure.

The default `Assert.Equal` string diff highlights the first mismatch
and gives the zero-based UTF-16 index. For example, an ordinary space and a non-breaking space
can look identical on screen. The message shows their Unicode values.

```text
First difference at index 7 (UTF-16):
Expected: Express[ ]delivery (U+0020)
Actual:   Express[\u00A0]delivery (U+00A0)
```

`[END]` means one string ended before the other. An emoji can occupy two UTF-16 positions.
The index points to the first differing unit. The brackets enclose a single Unicode code point,
which can be only part of a joined emoji or a character with a combining mark.

### Collection Assertions

```csharp
Assert.Contains(item, collection);          // Item exists in collection
Assert.DoesNotContain(item, collection);    // Item not in collection
Assert.Empty(collection);                   // Collection is empty
Assert.NotEmpty(collection);                // Collection has elements
Assert.Single(collection);                  // Exactly one element
Assert.All(collection, item => { ... });    // All items satisfy condition
Assert.Distinct(collection);                // No element occurs twice
Assert.Contains(key, dictionary);           // Key exists; returns its value

// One check for each element, in order. A different count fails.
Assert.Collection(collection, first => { ... }, second => { ... });

// Awaits each check before the next one starts
await Assert.AllAsync(collection, async item => { ... });
```

`Equal`, `NotEqual`, `Contains` and `DoesNotContain` also take an `IEqualityComparer<T>`. For two
sequences, `Equal` applies it to the elements.

`Assert.Equal` accepts sequences of different types, so an array or a collection expression can be
compared with a query: `Assert.Equal(["a", "b"], names.Order())`.

For arrays and `List<T>`, `Assert.Equal` compares elements in order. Elements that are arrays or
lists themselves are compared the same way, so `int[][]` and `List<byte[]>` work too. The message
gives the position in each of them: `[1][2]: Expected 5, Actual 6`. Up to 4.3.0, inner arrays were
compared by reference.

Other elements use their own equality. This includes inner sets, dictionaries, queries and
`GroupBy` results.

Two arrays must also have the same number of dimensions and the same lengths. An `int[2, 3]` differs
from an `int[3, 2]` and from an `int[6]` with the same elements, and the message shows both shapes:

```text
Expected shape: Int32[2, 3]
Actual shape:   Int32[3, 2]
```

To compare only the elements, flatten both sides: `Assert.Equal(grid.Cast<int>(), other.Cast<int>())`.

Two `byte[]` or `List<byte>` values that differ show the bytes around the first difference in hex:

```text
First difference at index 16 (0x10), bytes in hex:
Expected: ... 08 09 0A 0B 0C 0D 0E 0F [10] 11 12 13 14 15 16 17 18 19 1A 1B 1C 1D 1E 1F ...
Actual:   ... 08 09 0A 0B 0C 0D 0E 0F [FF] 11 12 13 14 15 16 17 18 19 1A 1B 1C 1D 1E 1F ...
```

`Assert.NotEqual` uses the default comparer, so two distinct arrays with identical elements pass.
Choose the assertion that matches the question you want the test to answer.

| Question | Assertion |
| --- | --- |
| Are these different objects? | `Assert.NotSame(before, after)` |
| Did their ordered elements change? | `Assert.NotSequenceEqual(before, after)` |
| Did their ordered elements change in 4.1.0? | `Assert.False(before.SequenceEqual(after))` for non-null sequences |

`NotSequenceEqual` uses the default element comparer. It treats two nulls as equal and a single
null as different. Compare nested sequences explicitly when the elements themselves are arrays.

The analyzer reports `NU0025` for `NotEqual` on one-dimensional arrays and `List<T>`.
It also reports shallow `NotSequenceEqual` comparisons when the elements are arrays or lists.
It skips null literals and cannot see through `object`, arbitrary collections or open type parameters.
The default is Info. Projects created with the updated template use a warning. To opt in from an
existing project, add this to its `.editorconfig`:

```ini
[*.cs]
dotnet_diagnostic.NU0025.severity = warning
```

### String Assertions

```csharp
Assert.StartsWith("Hello", text);      // Text starts with prefix
Assert.EndsWith("World", text);        // Text ends with suffix
Assert.Contains("substring", text);    // Text contains substring
```

These checks use ordinal, case-sensitive matching. The string overloads report a null value as
`<null>`, an empty value as `""` and a literal null marker as `"<null>"`.
Invisible characters and line breaks are escaped.

Quoted strings longer than 100 UTF-16 code units show up to
50 units from each end and an omitted count. A surrogate pair stays together.
String equality without a custom comparer still highlights the first difference.
Previews can include sensitive text. To keep values out of the assertion message, pass a
fixed message such as `Assert.Contains("ready", response, "Readiness check failed.")`.
The runner can also report test names, arguments and anything the test logs.

To check that text is absent, use `Assert.DoesNotContainSubstring("internal:", preview)`.
A null `preview` fails. An empty substring matches every string, so
it also fails. The default message reports the first match as a zero-based UTF-16 index
without printing the values. Use `Assert.DoesNotContain` for individual collection elements.

With 4.1.0 and a non-null string, use
`Assert.False(preview.Contains("internal:", StringComparison.Ordinal))`.

`Assert.Matches("^[0-9a-f]{40}$", commit)` checks a regular expression, and `Assert.DoesNotMatch`
checks that none of the text matches. A null string fails both. Pass a `Regex` to set options.

To use other comparison rules, add a `StringComparison`, as in
`Assert.Contains("ready", text, StringComparison.OrdinalIgnoreCase)`. For whole strings, pass a
comparer: `Assert.Equal("Ready", text, StringComparer.OrdinalIgnoreCase)`.

### Type Assertions

```csharp
var order = Assert.IsType<Order>(result);              // Exactly Order, returned as Order
var items = Assert.IsAssignableFrom<IEnumerable<int>>(result);  // Any assignable type
```

Both return the value with the checked type. A null value fails both. `Assert.IsNotType<T>` and
`Assert.IsNotAssignableFrom<T>` check the opposite, and a null value passes them.

### Structural diagnostics

Enable `NextUnit.StructuralDiagnostics` to keep argument values
out of runtime test names and suppress value previews in built-in comparisons. The default
keeps detailed names and failure messages. Add this inside the test project's `<Project>`
element and rebuild the executable.

```xml
<ItemGroup>
  <RuntimeHostConfigurationOption Include="NextUnit.StructuralDiagnostics" Value="true" />
</ItemGroup>
```

A custom host can call `AppContext.SetSwitch("NextUnit.StructuralDiagnostics", true)` before
using NextUnit. Each loaded copy of NextUnit.Core reads the setting once. Configure both
discovery and execution hosts when they run in separate processes.

- At runtime, argument cases such as `[Arguments]` and expanded data rows use their UID.
  Dynamic rows bypass display templates, custom formatters and row display names.
  A filter based on a previous display name may no longer match.
- String equality reports lengths and the first differing UTF-16 index. Collection
  equality stops at the first difference. Other comparisons can report types or null
  without calling display-only getters or formatting the input objects.
- Providers, tests, equality checks and comparers still run. User messages, exceptions,
  logs, tags, skip reasons and UIDs (including data keys) can still contain values.
  Generated source, static test indexes and compiled literals are unchanged.
  Keep sensitive data out of these locations.

For Microsoft.Testing.Platform, list the tests and copy an exact `uid` into the second
command. Use the same build and row order. A deferred data source selects the whole group.
For a positional UID see [positional UID safety](#positional-uid-safety).

```bash
dotnet run --no-build -- --list-tests json
dotnet run --no-build -- --filter-uid '<uid>' --minimum-expected-tests 1
```

### Shared diagnostics

Use this opt-in mode when NextUnit results will be read outside the development
environment. For a single
Microsoft.Testing.Platform run in a POSIX shell, set the environment variable in the test process.

```sh
NEXTUNIT_SHARED_DIAGNOSTICS=1 dotnet run --no-build -- --nextunit-json run.json --nextunit-html run.html
```

For a project-wide setting, add this inside the test project's `<Project>` and
rebuild the test executable.

```xml
<ItemGroup>
  <RuntimeHostConfigurationOption Include="NextUnit.SharedDiagnostics" Value="true" />
</ItemGroup>
```

A custom host can set `AppContext.SetSwitch("NextUnit.SharedDiagnostics", true)` before
loading NextUnit. Either setting enables this mode. Each loaded copy of NextUnit.Core
reads its settings once. The environment variable accepts `1` or `true` (case-insensitive).
Use the test application's own runtime configuration or an inherited environment variable.
A temporary `dotnet exec --runtimeconfig` override can be lost if TRX starts another process.
Restart long-lived discovery and execution hosts after a change.
For VSTest, set the environment variable in **both** hosts before starting them.
A library's runtime configuration need not be loaded by the test host.

| Data | NextUnit output in shared mode |
| --- | --- |
| Outcomes, counts, timing, selection guidance and UIDs | Kept, including public data keys |
| Display names, argument values, tags, categories and skip reasons | UIDs replace display names. Other details are withheld |
| Assertion and exception text, stack traces, file and line information | Details are withheld. Reported failures retain their outcome |
| Captured output, retry messages, artifact descriptions and attachments | Omitted from results |

In shared mode, NextUnit separates the public result from the test inputs before
publishing to Microsoft.Testing.Platform, VSTest or the JSON and HTML reports.
The shared result carries the public UID, selection information, outcome, timing and
a fixed omission notice where needed. TRX also keeps the class name. Discovery
still supplies method identifiers to the host.

Shared mode includes [structural diagnostics](#structural-diagnostics). NextUnit category
and tag filters and the VSTest adapter's filter still evaluate the original traits.
A display name filter can stop matching. Tools that group or filter published results
cannot see the omitted traits. The host filter itself can read the values it requests.

The platform may show a placeholder `InvalidOperationException` to carry the omission
notice. It does not identify the original exception type. To investigate, use a stable UID
to rerun the case in a private environment with a fresh host and both shared settings disabled.

Keep class, method, assembly and data source names, row keys and versions public.
Metadata needed for discovery can include type names. The setting controls NextUnit's runtime reporting.
It cannot filter direct console writes by tests, build logs, third-party loggers or data
added by a runner (such as machine names and test assembly paths). It does not remove
files written by tests or change generated code, binaries or static test indexes.
Review the complete log and artifacts before sharing them. Use the
[JSON and HTML handoff checklist](TEST_REPORTS.md#share-a-report) for reports.

### Numeric Assertions

```csharp
Assert.InRange(value, min, max);       // Value in range [min, max]
Assert.NotInRange(value, min, max);    // Value outside range [min, max]; min and max are inside
```

### Exception Assertions

```csharp
using NextUnit;

public class ExceptionTests
{
    [Test]
    public async Task InvalidInput_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(
            () => ArgumentException.ThrowIfNullOrEmpty(""), "Expected invalid input");
        Assert.NotNull(ex);

        await Assert.ThrowsAsync<FormatException>(
            () => Task.FromException(new FormatException("Invalid number")));
    }
}
```

The optional message is shown when the assertion fails. Check the returned exception to verify
its message. Always await `ThrowsAsync` so its failure reaches the test runner.
Use `DoesNotThrowAsync` for asynchronous operations. The analyzer warns with `NU0024`
when an assertion delegate discards a task or returns a nested task. It covers `All` and
`Collection` too, so use `AllAsync` for asynchronous checks. Await both layers
inside the delegate, or call `Unwrap()` on a `Task<Task>` before returning it.

`Throws<T>` and `ThrowsAsync<T>` accept subclasses. For example, an `ArgumentNullException`
satisfies `Throws<ArgumentException>`. Use `ThrowsExactly<T>` and
`ThrowsExactlyAsync<T>` to reject subclasses. On 4.1.0, check `error.GetType()` on the returned
exception. Always await either asynchronous assertion.

To check which argument was rejected, put the parameter name first:
`Assert.Throws<ArgumentNullException>("path", () => Open(null!))`. When a test needs the exception
only if there is one, `Assert.RecordException(action)` returns it or null.

### Date and Time Assertions

```csharp
Assert.Equal(expected, actual, TimeSpan.FromSeconds(1));   // At most one second apart
```

This works for `DateTime`, whose `Kind` is ignored, and for `DateTimeOffset`.

### Approximate Equality Assertions (New in v1.6)

For floating-point comparisons with tolerance:

```csharp
// Compare doubles with precision (decimal places)
Assert.Equal(3.14159, 3.14158, precision: 4);         // Pass
Assert.NotEqual(3.14, 2.71, precision: 2);            // Pass

// Compare decimals with precision
Assert.Equal(100.123456m, 100.123455m, precision: 5); // Pass
Assert.NotEqual(100.0m, 200.0m, precision: 0);        // Pass

// Handles special values
Assert.Equal(double.NaN, double.NaN, precision: 2);
Assert.Equal(double.PositiveInfinity, double.PositiveInfinity, precision: 2);
```

### Collection Comparison Assertions (New in v1.6)

Advanced collection comparisons:

```csharp
// Unordered equality - same elements in any order
var expected = new[] { 1, 2, 3, 4, 5 };
var actual = new[] { 5, 3, 1, 4, 2 };
Assert.Equivalent(expected, actual);

// Subset relationship - all elements of subset in superset
var subset = new[] { 2, 4 };
var superset = new[] { 1, 2, 3, 4, 5 };
Assert.Subset(subset, superset);

// Disjoint collections - no common elements
var collection1 = new[] { 1, 2, 3 };
var collection2 = new[] { 4, 5, 6 };
Assert.Disjoint(collection1, collection2);
```

### Custom Comparers (New in v1.6)

Use custom equality comparers for complex types:

```csharp
// Case-insensitive string comparison
Assert.Equal("hello", "HELLO", StringComparer.OrdinalIgnoreCase);

// Custom comparer for complex types
Assert.Equal(expected, actual, new MyCustomComparer());
```

## Lifecycle Methods

NextUnit supports multi-scope lifecycle methods:

```csharp
public class DatabaseTests
{
    // Runs before each test
    [Before(LifecycleScope.Test)]
    public void SetupTest()
    {
        // Initialize per-test resources
    }

    // Runs after each test
    [After(LifecycleScope.Test)]
    public void CleanupTest()
    {
        // Clean up per-test resources
    }

    // Runs once before all tests in this class
    [Before(LifecycleScope.Class)]
    public void SetupClass()
    {
        // Initialize shared resources
    }

    // Runs once after all tests in this class
    [After(LifecycleScope.Class)]
    public void CleanupClass()
    {
        // Clean up shared resources
    }

    [Test]
    public void FirstTest() { }

    [Test]
    public void SecondTest() { }
}
```

The class instance is created only when a class hook needs one. Static class setup hooks run before
the first test instance is constructed. A static test with only static test hooks needs no test
instance, even if its class uses an instance for class hooks.

If a host retries a failed session setup, NextUnit first runs the previous attempt's session
teardown hooks in reverse order. If a hook fails or is interrupted by cancellation, the host
cannot retry setup again in the same session. Cancellation still propagates to the caller.
Close releases the session's data sources without running those hooks twice.

### When a run selects no tests

`LifecycleScope.Session` and `LifecycleScope.Assembly` hooks wrap the tests a run selected. When
NextUnit's category, tag, or name filters select no tests, the run skips both
`[Before(LifecycleScope.Session)]` and `[After(LifecycleScope.Session)]`.
NextUnit writes one line to standard error naming how many
`[After(LifecycleScope.Session)]` hooks it skipped, so an empty selection never reads as a session
that tore down cleanly. Assembly-level fixtures in xUnit, NUnit, and MSTest are tied to the selected
tests the same way.

Session-shared data source instances are released either way. Data sources are expanded before the
row-level filter runs, so a run that ends up selecting nothing can still have constructed one, and
nothing else would dispose it.

Once the session is open, `[After(LifecycleScope.Session)]` runs whatever happens next -- including
when a `[Before(LifecycleScope.Session)]` hook throws partway through, because a hook that failed
halfway may already hold what its teardown releases. Session hooks are not inherited, so the scope
has no levels to unwind selectively: every `[After(LifecycleScope.Session)]` hook runs, in reverse
declaration order.

### When a class setup fails

A `[Before(LifecycleScope.Class)]` hook that throws fails that class and only that class. Every test
of the class is reported as failed, once each, carrying the setup exception, and the test bodies do
not run. The setup is not attempted again for the tests that follow it, `[Retry]` included. Every
other class in the assembly still runs, and the run as a whole still ends failed.

The class then cleans up as it does after any failure: its `[After(LifecycleScope.Class)]` hooks run
for the levels the setup reached, and the shared instance is disposed. `Assert.Skip` from a class
setup still skips the class rather than failing it, and cancelling the run still ends the whole run
rather than being reported as one class's failure. A test that `[DependsOn]` one of the failed tests
is reported skipped, exactly as it is when the test it depends on fails for any other reason.

## Inheritance from a base test class

Hooks and configuration attributes declared on a base test class apply to every class derived from
it. This is what xUnit, NUnit, and MSTest all do, and what NextUnit did not do before 3.0.0.

`[Before]` hooks run base class first and then derived; `[After]` hooks unwind in the opposite
order, derived class first and then base. Only the class levels reverse -- several hooks declared in
one class keep their declaration order in both directions.

```csharp
public class DatabaseFixture
{
    [Before(LifecycleScope.Test)]
    public void OpenConnection() { }

    [After(LifecycleScope.Test)]
    public void CloseConnection() { }
}

public class OrderTests : DatabaseFixture
{
    [Before(LifecycleScope.Test)]
    public void SeedOrders() { }

    // OpenConnection, SeedOrders, the test, then CloseConnection.
    [Test]
    public void Reads() { }
}
```

Rules worth knowing before you rely on it:

- **A hook must be `public` or `internal`.** The generated registry calls it from outside your class,
  so a `protected` or `private` hook is reported as `NEXTUNIT015` rather than silently skipped.
- **A hook cannot be an explicit interface implementation.** The registry calls a hook through its
  declaring type, and `void IFixture.Setup()` is reachable only through the interface, so it is
  reported as `NEXTUNIT017`. Implement the member implicitly instead -- a `public void Setup()` that
  satisfies the interface. Unlike the rule above, this one is reported where the hook is declared
  even if nothing in that project derives from the class, because a project that references the
  assembly cannot see the member at all and so could never report it.
- **Overriding a hook replaces it.** The hook runs once, from the base class's position, and the body
  that runs is the most derived override. Overriding it with an empty body is the supported way to
  opt one derived class out of an inherited hook.
- **Hiding a hook with `new` does not replace it.** A `new` method is a different method, so an
  annotated one is a second hook and both run.
- **`LifecycleScope.Class` hooks run once per derived class**, not once for the whole hierarchy.
- **`LifecycleScope.Assembly` and `LifecycleScope.Session` hooks are not inherited.** They already run
  once per assembly or host session. One solution run can start several hosts. A base
  class in a *referenced* assembly contributes its Test and Class hooks, but its assembly and session
  hooks belong to the assembly that declared them.
- **Order within one class is declaration order.** Across the parts of a `partial` class, or for a
  base class read from a referenced assembly, the order among that class's own hooks is whatever the
  compiler reports and is not part of the contract. Declare one hook per scope per class if order
  matters.
- **`[After]` hooks run after a failure, but only for the classes that were reached.** A class counts
  as reached as soon as the engine starts its part of the setup, so a `[Before]` that throws halfway
  still runs that class's `[After]` hooks -- what it had already acquired still has to be released.
  Classes further down the chain were never reached, so their `[After]` hooks do not run. If a
  `[Before]` on a base class throws, the derived class's `[After]` hooks are skipped and the base
  class's are not.
- **A `[Timeout]` does not bound an `[After]` hook.** Teardown is passed the run's cancellation token
  rather than the timeout's, because a timed-out test is exactly when cleanup matters and the timeout
  has already fired by then. `TestContext.Current.CancellationToken` still describes the attempt, so
  inside an `[After]` running after a timeout it reads as cancelled while the token the hook is
  handed does not. A hook that can hang needs its own deadline.
- **A failing `[After]` fails the test and ends its attempts.** Its exception is reported alongside the
  test's own, the test's first, and a cleanup failure makes the attempt terminal, so `[Retry]` does not
  run again after one -- exactly as it has always behaved when a disposer throws.
  `IDisposable` or `IAsyncDisposable` on the test class
  is still the stronger guarantee: the engine disposes the instance after every attempt whatever
  happened, including after a teardown hook threw, and a base class's `Dispose` runs for a derived
  instance without any framework involvement.

Attributes follow the same nearest-declaration-wins rule, resolved through the method, then the
method it overrides, then the class, then its base classes, then the assembly where the attribute
allows one:

| Inherited | Not inherited |
| --- | --- |
| `[Timeout]`, `[Retry]`, `[Retry<TPolicy>]`, `[Flaky]` | `[Test]` |
| `[ExecutionPriority]`, `[ParallelLimit]`, `[ParallelGroup]`, `[NotInParallel]` | `[Arguments]`, `[TestData]`, `[ClassDataSource<T>]` |
| `[Culture]`, `[UICulture]`, `[InvariantCulture]` | `[Matrix]`, `[MatrixExclusion]`, `[Values]`, `[ValuesFrom<T>]`, `[ValuesFromMember]` |
| `[Category]`, `[Tag]`, `SkipConditionAttribute` (accumulated across every level) | `[Repeat]`, `[DependsOn]`, `[Skip]`, `[DisplayName]` |
| `[Explicit]`, `[DisplayNameFormatter]`, `[DisplayNameFormatter<T>]` | `[Before]`, `[After]` (see the hook rules above) |

The line is that configuration is inherited and the test set is not: an attribute that decides
whether a method is a test, what data it runs with, or how many cases it expands to stays where it
was written. `[Category]` and `[Tag]` accumulate rather than resolve, duplicates included, and
nothing removes an inherited one -- move the attribute down to the classes that want it.

`[Test]` itself is not inherited, so an override that does not carry `[Test]` is not discovered as a
separate test; the test belongs to the class that declares the attribute.

## Parallel Execution

NextUnit runs tests in parallel by default for maximum performance:

```csharp
// Each test of this class runs alone
[NotInParallel]
public class SerialTests
{
    [Test]
    public void Test1() { }

    [Test]
    public void Test2() { }
}

// These tests never overlap with a test that has the same key, but can run next to others
[NotInParallel("orders.db")]
public class OrderTests
{
    [Test]
    public void Test1() { }

    [Test]
    public void Test2() { }
}

// Limit parallel execution to 4 concurrent tests
[ParallelLimit(4)]
public class LimitedParallelTests
{
    [Test]
    public void Test1() { }

    [Test]
    public void Test2() { }
}
```

Prefer a key when you know what the tests share. Without one, nothing else runs at the same time,
which slows down a large suite.

`[NotInParallel]` takes precedence over `[ParallelGroup]`, including when one attribute is inherited.
Other members of the parallel group can still run together.

## Test Dependencies

Ensure tests run in a specific order:

```csharp
public class IntegrationTests
{
    [Test]
    public void Step1_Initialize() { }

    [Test]
    [DependsOn(nameof(Step1_Initialize))]
    public void Step2_Process() { }

    [Test]
    [DependsOn(nameof(Step2_Process))]
    public void Step3_Verify() { }
}
```

When filtering a run, select each test's prerequisites as well. `[DependsOn]` is a hard dependency:
if a selected test's prerequisite is missing from the selected set, NextUnit reports a missing
dependency error before executing that set. This also applies to source-based VSTest filters;
excluded prerequisites are not automatically executed.

When a prerequisite expands into multiple cases, the dependent waits for all selected rows and
repetitions. A failed or skipped row blocks the dependent unless it sets `ProceedOnFailure = true`.
Name-based dependencies cover all selected overloads. The generator checks their dependencies
together for cycles, regardless of declaration order.

Microsoft.Testing.Platform applies a request's `--filter-uid` selection to the cases that passed
NextUnit's filters. Each UID must match exactly. Session setup can already have run when the request
arrives, even if no UID matches. A session that entered setup still runs teardown when it closes.
Selecting a deferred placeholder runs the whole source. When a prerequisite is missing, the platform
reports an error for each affected test and marks the remaining runnable cases as skipped.

## Execution Priority

Higher priorities are scheduled first within a batch of ready tests. Parallel groups, serial
constraints and concurrency limits can split a dependency level into separate batches. A lower
priority in an earlier batch can run first, and parallel tests can finish in any order.
Use `[DependsOn]` when one test must finish before another starts.

```csharp
public class PriorityTests
{
    // Higher priority within this batch
    [Test]
    [ExecutionPriority(100)]
    public void HighPriorityTest() { }

    [Test]
    [ExecutionPriority(10)]
    public void LowPriorityTest() { }

    [Test]  // Default priority is 0
    public void DefaultPriorityTest() { }
}

// Class-level priority sets default for all tests in the class
[ExecutionPriority(50)]
public class ModeratelyImportantTests
{
    [Test]
    public void Test1() { }  // Priority 50

    [Test]
    [ExecutionPriority(100)]  // Override class level
    public void ImportantTest() { }  // Priority 100
}
```

**Note**: Execution priority only affects tests at the same dependency level. Tests with
`[DependsOn]` still wait for their dependencies regardless of priority.

## Skipping Tests

`[Skip]` keeps a test out of the run entirely, and the reason travels to the result:

```csharp
// Skip with reason
[Test]
[Skip("Waiting for bug fix #123")]
public void PendingTest() { }
```

### Skip on a Condition

When the machine decides, derive your own attribute from `SkipConditionAttribute` and put it on
methods or classes:

```csharp
public sealed class RequiresDatabaseAttribute : SkipConditionAttribute
{
    public override string? GetSkipReason() =>
        Environment.GetEnvironmentVariable("DB_CONNECTION") is null
            ? "DB_CONNECTION is not configured"
            : null;
}

[Test]
[RequiresDatabase]
public void ListsOrders() { }
```

Null runs the test, and any other string skips it. All conditions apply together: those on the
method, the methods it overrides, the class and its base classes. This holds even when your attribute
sets `Inherited = false`.

NextUnit asks once for each test method in a run, after session setup and before assembly setup.
A skipped test creates no instance, runs no class or test hooks and does not read a deferred data source.
If conditions leave no test to run, assembly hooks do not run either.
Discovery does not ask, so `--list-tests` still shows the test. If `GetSkipReason` throws, the test
is reported as an error.

The attribute type must be `public` or `internal`, and not nested in a private or protected scope.
Otherwise the build fails with `NEXTUNIT016`.

### Skip from a Running Test

When only the running test can decide, skip from inside it. `Assert.Skip` always skips,
`Assert.SkipWhen` skips when the condition holds, and `Assert.SkipUnless` skips when it does not:

```csharp
[Test]
public void ReadsFromTheDatabase()
{
    Assert.SkipUnless(
        Environment.GetEnvironmentVariable("DB_CONNECTION") is not null,
        "DB_CONNECTION is not configured");

    // Reaches here only when the connection string is present.
}
```

`Assert.SkipOnWindows`, `Assert.SkipOnLinux`, `Assert.SkipOnMacOS`, and `Assert.SkipOnFreeBSD` are
shorthands for the platform case. Each takes an optional reason and falls back to a default message.

This form differs in more than syntax. A runtime skip starts the test, so the constructor,
the test-scoped `[Before]` hooks, and everything before the skip call have already run, and any
artifacts collected up to that point are kept. The result is reported as skipped rather than failed,
and it is never retried: `[Retry]` ends the sequence on a runtime skip the same way it ends on a
pass.

## Retrying Failed Tests

`[Retry(count)]` runs a failing test again until it passes or the attempt budget is spent. The count
includes the first attempt, so `[Retry(3)]` means at most three runs. An optional second argument
adds a delay in milliseconds between attempts.

```csharp
public class OrderTests
{
    [Test]
    [Retry(3)]
    public async Task PlacesOrder() { }

    [Test]
    [Retry(3, 200)]  // Wait 200ms before each retry
    public async Task PlacesOrderWithBackoff() { }
}

// A class-level budget applies to every test in the class
[Retry(2)]
public class FlakyIntegrationTests
{
    [Test]
    public async Task ReadsFromTheApi() { }

    [Test]
    [Retry(4)]  // Method level replaces the class declaration entirely
    public async Task ReadsFromTheSlowApi() { }
}
```

Timeouts, runtime skips, and run cancellation are never retried, and neither is a failure that came
from cleaning up after the test rather than from the test: an `[After]` hook that threw, or a
`Dispose` that threw, ends the attempts where it happened. A `[Timeout]` budget applies to each
attempt separately. A retry count below 1 is reported as `NU0017`. A timeout must be positive at
method, class and assembly scope (`NU0006`). If the analyzer is disabled, an invalid timeout
falls back to the enclosing scope.

A test body receives a token scoped to its current attempt. NextUnit waits for cancellation
callbacks to finish before disposing the instance. During disposal, read `TestContext.Current.CancellationToken`
again to observe host cancellation. A token saved from the body stops receiving new notifications
when the attempt ends. A timeout that already fired remains visible.

Pass the supplied cancellation token to asynchronous work. If the timeout fires and the test returns
normally, NextUnit still reports a timeout. It cannot forcibly interrupt code that ignores cancellation.
An ordinary constructor failure follows the test's retry policy. A failed class fixture constructor
is reported for each affected test and does not stop unrelated classes.

### Retrying Selectively

By default every other failure is retried. To decide per failure, implement `IRetryPolicy` and attach
it with `[Retry<TPolicy>(count)]`:

```csharp
using NextUnit;

public sealed class RetryTransientFailures : IRetryPolicy
{
    public ValueTask<bool> ShouldRetryAsync(RetryContext context) =>
        ValueTask.FromResult(context.Exception is HttpRequestException or TimeoutException);
}

public class ApiTests
{
    [Test]
    [Retry<RetryTransientFailures>(3)]
    public async Task ReadsFromTheApi() { }
}
```

`RetryContext` carries the failure and everything needed to judge it:

| Member | Meaning |
| ------ | ------- |
| `Exception` | The exception that failed the attempt |
| `TestContext` | The `ITestContext` of the attempt, including `StateBag` and `Output` |
| `Attempt` | The one-based number of the attempt that just failed |
| `MaxAttempts` | The total budget, so a policy can see how much is left |
| `CancellationToken` | The run token, for a policy that waits or probes before deciding |

The decision is asynchronous, so a policy may consult a health endpoint or wait for a dependency
before answering. Rules worth knowing:

- The policy is consulted only when another attempt is available. It never runs after the last
  attempt, and never for a passing, skipped, timed-out, or cancelled attempt.
- One policy instance is created per test execution, on the first decision, and reused for the
  remaining decisions of that test. Instances are never shared between tests and are never disposed.
- A policy that throws does not silently mean "yes" or "no": the test's own failure and the policy
  failure are reported together, and no further attempt runs.
- The policy type needs a public parameterless constructor. The `new()` constraint on
  `[Retry<TPolicy>]` makes the compiler enforce that, and the generator emits a direct constructor
  call so policies work under Native AOT without reflection.
- Because the constructor call is direct, the policy must be visible from the generated registry:
  `internal` or `public`, and not nested inside a private or protected scope. A policy that is not is
  reported as `NU0016`, or as `NEXTUNIT016` when the `[Retry<TPolicy>]` is inherited from a base
  class -- which since 3.0.0 it can be, and a policy reachable in the assembly that declared the base
  class is not necessarily reachable here. `NEXTUNIT016` covers a `[DisplayNameFormatter]` or
  `[DisplayNameFormatter<T>]` type and a skip condition the same way, wherever it is declared.
- Applying both `[Retry]` and `[Retry<TPolicy>]` to the same method or class is reported as `NU0015`.

### Observing Attempts

`ITestContext.RetryAttempt` is the one-based number of the attempt currently running. It is 1 on the
first attempt of every test, whether or not `[Retry]` is applied:

```csharp
using NextUnit;
using NextUnit.Core;

public class AttemptTests
{
    [Test]
    [Retry(3)]
    public void RecordsAttemptNumber()
    {
        var context = TestContext.Current!;
        context.Output.WriteLine($"Attempt {context.RetryAttempt}");
        Assert.True(context.RetryAttempt >= 2);
    }
}
```

The first attempt fails and the second passes. When a retried test ultimately fails, its output ends
with a line recording how many attempts ran:

```text
[NextUnit] Test failed after 2 of 5 attempts.
```

Attempts run, not attempts budgeted, so this shows when a policy stopped the sequence early. Every
way a retried test can end in failure carries it: an exhausted budget, a policy that declined, a
policy that threw, a timeout, and a failing `Dispose`. A test that eventually passed does not, and
neither does a runtime skip. NextUnit keeps no separate retry statistics; the attempt count reaches
you through the ordinary test result.

Each attempt is a complete test execution. A new test class instance is created and disposed, the
test-scoped `[Before]` hooks run again, and the context is rebuilt, so `StateBag` entries, captured
output, and attached artifacts do not carry over from a discarded attempt. Only the final attempt's
output and artifacts are reported. State that must survive a retry belongs in a static field or in
class-scope state.

## Limiting captured output

You can limit how much diagnostic text a test keeps in its results.
For example, this GitHub Actions step sets a limit of 65,536 UTF-16 code units per attempt.

```yaml
- name: Run tests
  env:
    NEXTUNIT_MAX_OUTPUT_CHARS: '65536'
  run: dotnet test --configuration Release
```

NextUnit reads `NEXTUNIT_MAX_OUTPUT_CHARS` once at the start of each execution run. An unset
or empty value keeps all output. Use decimal digits from `0` through `2147483647`. Invalid
settings stop the run before test execution. The error names the variable and omits its value.

- A positive limit keeps the beginning of the output, including line endings. The injected
  `ITestOutput` and `TestContext.Current.Output` share one allowance. A retry starts fresh.
- When a line overflows, NextUnit keeps as much as fits without splitting a surrogate pair or
  a CRLF sequence. It places `[NextUnit] Test output truncated.` on a separate line once.
  The separator, marker and retry failure summary are outside the limit.
- `0` discards user output without a marker. A final retry failure still includes the attempt count.

The limit applies to the text NextUnit retains. Formatting still runs and can throw.
Test names, exceptions, direct console writes and artifacts use separate paths. A report
may store the same text in multiple fields. Avoid writing secrets to any of these channels.

## Controlling the Culture

Tests that format or parse dates, numbers, or currency depend on `CultureInfo.CurrentCulture`, so
they pass on one machine and fail on another. `[Culture]` pins the culture a test runs under, and
`[UICulture]` pins the culture used to look up localized resources.

```csharp
public class FormattingTests
{
    [Test]
    [Culture("de-DE")]
    public void ParsesTheGermanDecimalSeparator()
    {
        Assert.Equal(1234.5, double.Parse("1234,5"));
    }

    [Test]
    [UICulture("ja-JP")]
    public void LooksUpJapaneseResources() { }
}
```

`[InvariantCulture]` is shorthand for setting both to the invariant culture, which is the usual way
to make a test independent of the machine it runs on:

```csharp
[InvariantCulture]
public class InvariantFormattingTests
{
    [Test]
    public void FormatsTheSameEverywhere()
    {
        Assert.Equal("1234.5", 1234.5.ToString());
    }
}
```

All three attributes apply at assembly, class, and method level. Each axis resolves on its own and
the most specific declaration wins, so a method can override the culture while inheriting the UI
culture from its class or assembly:

```csharp
[assembly: UICulture("fr-FR")]

[Culture("de-DE")]
public class MixedTests
{
    [Test]
    [Culture("ja-JP")]  // ja-JP formatting, fr-FR resources
    public void Mixed() { }
}
```

Because `[InvariantCulture]` only supplies the axes a level leaves unspecified, combining it with an
explicit attribute is a composition rather than a conflict: `[InvariantCulture]` with
`[UICulture("ja-JP")]` means invariant formatting with Japanese resources.

The culture covers the whole test attempt -- constructor, test-scoped `[Before]` and `[After]` hooks,
the test method, and disposal -- and is applied again for each `[Retry]` attempt, so an attempt that
changes the culture cannot decide what the next one starts from. It is set inside the test's own
asynchronous flow, so tests running in parallel each see their own culture and never each other's,
and the previous culture is put back after a pass, a failure, a timeout, and a cancellation alike.

Two limits are worth knowing. Display names are built during discovery rather than execution, so a
declared culture does not change them. And a name that matches no culture on the machine running the
test fails that test with a message naming it; only names that no machine could accept, such as one
containing a space, are rejected at build time as `NU0018`.

> **Coming from NUnit**: `[Culture]` here does what NUnit's `[SetCulture]` does. NUnit's own
> `[Culture]` attribute *filters* which tests run, which NextUnit has no equivalent for.

## Best Practices

1. **Use descriptive test names**: `MethodName_Scenario_ExpectedResult`
2. **Keep tests focused**: One assertion per test when possible
3. **Use parameterized tests**: Reduce duplication with `[Arguments]`
4. **Leverage parallel execution**: Most tests should run in parallel
5. **Use lifecycle scopes wisely**: Share expensive setup at class/assembly level
6. **Add skip reasons**: Always explain why a test is skipped

## Next Steps

- Read [Best Practices Guide](BEST_PRACTICES.md) for advanced patterns
- See [Migration Guide](MIGRATION_FROM_XUNIT.md) if coming from xUnit
- Check [Performance Analysis](PERFORMANCE.md) for benchmarks and optimization tips
- View [CI/CD Integration](CI_CD_INTEGRATION.md) for continuous integration setup

## Getting Help

- **GitHub Issues**: <https://github.com/crane-valley/NextUnit/issues>
- **Documentation**: <https://github.com/crane-valley/NextUnit/wiki>
- **Examples**: See `samples/NextUnit.SampleTests` in the repository

## What's Different from xUnit?

| Feature | xUnit | NextUnit |
| ------- | ----- | -------- |
| Test Attribute | `[Fact]` | `[Test]` |
| Parameterized | `[Theory]` + `[InlineData]` | `[Test]` + `[Arguments]` |
| Discovery | Reflection at runtime | Source generator (faster) |
| Parallelism | Configurable, limited | Fine-grained with `[ParallelLimit]` |
| Lifecycle | Constructor + `IDisposable` | Multi-scope `[Before]`/`[After]` |
| AOT Support | Limited | Full Native AOT compatible |

Welcome to the future of .NET testing!
