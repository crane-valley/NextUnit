# Migrating from xUnit to NextUnit

This guide maps xUnit tests to NextUnit. Start with one class and check both passing and failing
cases. Some assertions keep the same name but accept different inputs.

This guide, like the rest of the documentation on `main`, describes NextUnit as it stands there while
pinning the latest released version, so between releases it can mention an API the pinned version
does not ship yet; to read it as it stood for an earlier release, check out that release's git tag.

## Why Migrate to NextUnit?

- **Generated discovery** - The same registry is used for regular and Native AOT builds
- **Parallel control** - Set concurrency limits with `[ParallelLimit]` and exclusions with `[NotInParallel]`
- **Multi-scope lifecycle** - Test, Class, Assembly, and Session scopes
- **Single test attribute** - Use `[Test]` for ordinary and parameterized tests
- **Familiar assertion API** - The `Assert.*` calls listed in [Step 4](#assertions-that-compile-unchanged) keep their shape

## Quick Migration Checklist

- [ ] Update project references
- [ ] Replace `[Fact]` with `[Test]`
- [ ] Replace `[Theory]` + `[InlineData]` with `[Test]` + `[Arguments]`
- [ ] Convert fixtures to lifecycle attributes
- [ ] Update parallel execution configuration
- [ ] Run tests and verify

## Step 1: Update Project References

### Remove xUnit Packages

```bash
dotnet remove package xunit
dotnet remove package xunit.runner.visualstudio
dotnet remove package Microsoft.NET.Test.Sdk
```

### Add NextUnit Packages

```bash
# Add the complete NextUnit package
dotnet add package NextUnit
```

### Update .csproj

**Before (xUnit)**:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <IsPackable>false</IsPackable>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="xunit" Version="2.6.0" />
    <PackageReference Include="xunit.runner.visualstudio" Version="2.6.0" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.8.0" />
  </ItemGroup>
</Project>
```

**After (NextUnit)**:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="NextUnit" Version="4.3.0" />
  </ItemGroup>
</Project>
```

**Note**: The `NextUnit` meta-package automatically includes all required dependencies
(runtime, Microsoft.Testing.Platform integration, source generator, analyzers, and the TRX reporter).
Check [TRX compatibility](CI_CD_INTEGRATION.md#trx-reports) before enabling reports.
No `OutputType=Exe`, `Program.cs`, or separate analyzer reference is needed.

For repository-wide `dotnet test` on the .NET 10 SDK, select Microsoft.Testing.Platform in
`global.json`:

```json
{
  "test": {
    "runner": "Microsoft.Testing.Platform"
  }
}
```

## Step 2: Update Test Attributes

### Basic Tests

**xUnit**:

```csharp xunit
using Xunit;

public class CalculatorTests
{
    [Fact]
    public void Add_TwoNumbers_ReturnsSum()
    {
        var result = 2 + 2;
        Assert.Equal(4, result);
    }
}
```

**NextUnit**:

```csharp
using NextUnit;

public class CalculatorTests
{
    [Test]  // Just change [Fact] to [Test]
    public void Add_TwoNumbers_ReturnsSum()
    {
        var result = 2 + 2;
        Assert.Equal(4, result);  // Assertions unchanged!
    }
}
```

There is no `using` for NextUnit in `ImplicitUsings`, so add `using NextUnit;` to every test file, or a
`global using NextUnit;` once per project.

### Parameterized Tests

**xUnit**:

```csharp xunit
using Xunit;

public class AdditionTests
{
    [Theory]
    [InlineData(1, 2, 3)]
    [InlineData(5, 5, 10)]
    [InlineData(10, -5, 5)]
    public void Add_ParameterizedTests(int a, int b, int expected)
    {
        var result = a + b;
        Assert.Equal(expected, result);
    }
}
```

**NextUnit**:

```csharp
using NextUnit;

public class AdditionTests
{
    [Test]  // Use [Test] instead of [Theory]
    [Arguments(1, 2, 3)]        // [Arguments] instead of [InlineData]
    [Arguments(5, 5, 10)]
    [Arguments(10, -5, 5)]
    public void Add_ParameterizedTests(int a, int b, int expected)
    {
        var result = a + b;
        Assert.Equal(expected, result);  // Same!
    }
}
```

`[Test]` is required alongside `[Arguments]`. xUnit infers the test from `[Theory]` plus its data
attribute; NextUnit does not, and reports a data-source attribute without `[Test]` as `NU0013` at
build time.

### Skipping Tests

**xUnit**:

```csharp xunit
using Xunit;

public class FeatureTests
{
    [Fact(Skip = "Not implemented yet")]
    public void FutureFeature()
    {
        // ...
    }
}
```

**NextUnit**:

```csharp
using NextUnit;

public class FeatureTests
{
    [Test]
    [Skip("Not implemented yet")]  // Separate [Skip] attribute
    public void FutureFeature()
    {
        // ...
    }
}
```

A class derived from `FactAttribute` that sets `Skip` in its constructor becomes a
[skip condition](GETTING_STARTED.md#skip-on-a-condition). Keep `[Test]` next to it:

```csharp
using NextUnit;

public sealed class WindowsOnlyAttribute : SkipConditionAttribute
{
    public override string? GetSkipReason() =>
        OperatingSystem.IsWindows() ? null : "Needs Windows";
}

public class RegistryTests
{
    [Test]
    [WindowsOnly]
    public void ReadsTheRegistry()
    {
        // ...
    }
}
```

It also replaces the `SkipWhen` and `SkipUnless` properties of xUnit v3.

### Test Categorization

**xUnit**:

```csharp xunit
using Xunit;

public class TraitTests
{
    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Priority", "High")]
    public void DatabaseTest() { }
}
```

**NextUnit**:

```csharp
using NextUnit;

public class TraitTests
{
    [Test]
    [Category("Integration")]  // Clearer attribute names
    [Tag("High")]              // Tags for additional metadata
    public void DatabaseTest() { }
}
```

### Running Part of a Suite

NextUnit has one option for each kind of filter in place of a filter expression:

```bash
# dotnet test --filter "FullyQualifiedName~CalculatorTests"
dotnet run -- --test-class CalculatorTests

# dotnet test --filter "Category=Integration"
dotnet run -- --category Integration
```

Several include filters select tests that match any of them. See
[Running Tests](GETTING_STARTED.md#running-tests) for the other options.

## Step 3: Convert Fixtures

### Class Fixtures

**xUnit**:

```csharp xunit
using Xunit;

public class DatabaseFixture : IDisposable
{
    public DatabaseConnection Connection { get; }

    public DatabaseFixture()
    {
        Connection = new DatabaseConnection();
    }

    public void Dispose()
    {
        Connection?.Dispose();
    }
}

public class DatabaseTests : IClassFixture<DatabaseFixture>
{
    private readonly DatabaseFixture _fixture;

    public DatabaseTests(DatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public void Test1()
    {
        var result = _fixture.Connection.Query("SELECT 1");
        Assert.Equal(1, result);
    }
}
```

**NextUnit**:

```csharp
using NextUnit;

public sealed class DatabaseConnection : IDisposable
{
    public int Query(string sql) => 1;

    public void Dispose() { }
}

public class DatabaseTests
{
    private static DatabaseConnection? _connection;

    [Before(LifecycleScope.Class)]  // Runs once before all tests
    public static void SetupDatabase()
    {
        _connection = new DatabaseConnection();
    }

    [After(LifecycleScope.Class)]  // Runs once after all tests
    public static void CleanupDatabase()
    {
        _connection?.Dispose();
    }

    [Test]
    public void Test1()
    {
        var result = _connection!.Query("SELECT 1");
        Assert.Equal(1, result);
    }
}
```

The class-scoped hooks and the field they share are `static`, and that is not a style choice. NextUnit
builds one instance of the class to run the class-scoped hooks on and a separate instance for each
test, so an instance `[Before(LifecycleScope.Class)]` compiles and runs but writes its fields on an
object no test ever sees. An xUnit `IClassFixture<T>` held in an instance field therefore needs its
state moved as well as its attribute changed: make the field `static`, as above.

Making it `static` shares it more widely than xUnit did, so check the fixture is safe to use
concurrently before you rely on the conversion. xUnit runs the tests within one class one at a time,
which is why a class fixture can hold a connection that is not thread-safe; NextUnit runs them in
parallel unless told otherwise, so the same connection is now reachable from several tests at once.
Add `[NotInParallel("name of the shared object")]` to the class when the object cannot take that. Its
tests then run one at a time, as in xUnit, while other classes continue.

### Collection Fixtures

**xUnit**:

```csharp xunit
using Xunit;

[CollectionDefinition("Database collection")]
public class DatabaseCollection : ICollectionFixture<DatabaseFixture>
{
}

[Collection("Database collection")]
public class FirstDatabaseTests
{
    [Fact]
    public void Test1() { }
}

[Collection("Database collection")]
public class SecondDatabaseTests
{
    [Fact]
    public void Test1() { }
}
```

**NextUnit**:

```csharp
using NextUnit;

// Use Assembly-scoped lifecycle for shared setup across classes
public class FirstDatabaseTests
{
    [Before(LifecycleScope.Assembly)]  // Runs once for the assembly
    public static void SetupDatabase()
    {
        // Initialize shared database
    }

    [After(LifecycleScope.Assembly)]
    public static void CleanupDatabase()
    {
        // Clean up shared database
    }

    [Test]
    public void Test1() { }
}

public class SecondDatabaseTests
{
    [Test]
    public void Test1() { }
}
```

## Step 4: Update Assertions

Good news: **the assertions listed below carry over with their call shape unchanged.** That is a narrower promise
than "identical", and the difference matters during a bulk rewrite: a call that still compiles can
still decide differently. The listing below is what the compile check guarantees, and
[Where the behavior differs](#where-the-behavior-differs) is the part to read before you trust a
migrated suite that passes.

### Assertions That Compile Unchanged

Each group below is a signature listing rather than a runnable test: the parameters stand in for the
values you assert on, so the calls read exactly as they do in your xUnit code.

```csharp
using NextUnit;

public static class AssertionsThatCompileUnchanged
{
    // Basic assertions
    public static void Basics(bool condition, int expected, int actual, int notExpected, object? value)
    {
        Assert.True(condition);
        Assert.False(condition);
        Assert.Equal(expected, actual);
        Assert.NotEqual(notExpected, actual);
        Assert.Null(value);
        Assert.NotNull(value);
    }

    // Type assertions: IsType requires the exact type, IsAssignableFrom accepts derived types
    public static void Types(object value)
    {
        string text = Assert.IsType<string>(value);
        IEnumerable<char> characters = Assert.IsAssignableFrom<IEnumerable<char>>(value);
    }

    // Collection assertions
    public static void Collections(int item, IEnumerable<int> collection)
    {
        Assert.Contains(item, collection);
        Assert.DoesNotContain(item, collection);
        Assert.Empty(collection);
        Assert.NotEmpty(collection);
        Assert.Single(collection);
        Assert.All(collection, element => { });
        Assert.Collection(collection, first => { }, second => { });
        Assert.Distinct(collection);
        Assert.Equal([1, 2], collection);
        Assert.Equal([1, 2], collection, EqualityComparer<int>.Default);
    }

    // As in xUnit, Contains returns the value for the key
    public static void Dictionaries(string key, Dictionary<string, int> dictionary)
    {
        int value = Assert.Contains(key, dictionary);
        Assert.DoesNotContain(key + key, dictionary);
    }

    // String assertions
    public static void Strings(string prefix, string suffix, string substring, string pattern, string text)
    {
        Assert.StartsWith(prefix, text);
        Assert.EndsWith(suffix, text);
        Assert.Contains(substring, text);
        Assert.Contains(substring, text, StringComparison.OrdinalIgnoreCase);
        Assert.Matches(pattern, text);
        Assert.DoesNotMatch(pattern, text);
    }

    // Dates within a tolerance
    public static void Dates(DateTime expected, DateTime actual) =>
        Assert.Equal(expected, actual, TimeSpan.FromSeconds(1));

    // Numeric assertions
    // As in xUnit, min and max are both inclusive: InRange passes when value equals
    // either bound, and NotInRange treats those values as inside the range and fails.
    public static void Ranges(int value, int min, int max)
    {
        Assert.InRange(value, min, max);
        Assert.NotInRange(value, min, max);
    }
}
```

### Checking that a substring is absent

`Assert.DoesNotContain(item, collection)` checks collection elements in NextUnit. For two strings,
use `Assert.DoesNotContainSubstring(unexpectedSubstring, actual)`.
It uses ordinal comparison and fails when `actual` is null. In 4.1.0, use
`Assert.False(actual.Contains(unexpectedSubstring, StringComparison.Ordinal))` with non-null strings.

### Where the Behavior Differs

These familiar call shapes survive the migration and change their rule, so the compiler cannot warn
you and a green suite is not proof the migration was faithful.

| Assertion | xUnit | NextUnit |
| --------- | ----- | -------- |
| `Assert.Throws<T>`, `Assert.ThrowsAsync<T>` | Exact exception type; `ThrowsAny<T>` is the assignable form | Matches `T` and its subtypes |
| `Assert.StartsWith`, `EndsWith`, `Contains` (string) | `StringComparison.CurrentCulture` by default | Always `StringComparison.Ordinal` |
| `Assert.All` | Runs every element and aggregates the failures | Stops at the first failing element |
| `Assert.Subset` | The superset comes first | The subset comes first |
| `Assert.NotEqual` on a sequence | Structural, so two arrays holding the same values are equal and the assertion fails | `EqualityComparer<T>.Default`, which is reference equality for arrays and `List<T>`, so the assertion passes |
| `Assert.Equal` on a nested sequence | Recurses into every inner sequence | Recurses into inner arrays and lists. Other inner sequences use their own equality, so the assertion can fail |
| `Assert.Equal` on a `HashSet<T>` or `Dictionary<TKey, TValue>` | Compares members and key-value pairs, ignoring order | Compares in enumeration order, so the assertion can fail when the two enumerate differently |

An `ArgumentNullException` satisfies `Assert.Throws<ArgumentException>` here. To preserve xUnit's
exact type requirement on 4.1.0, compare the returned exception's type as shown below. In 4.2.0,
use `Assert.ThrowsExactly<ArgumentException>(action)` or
`await Assert.ThrowsExactlyAsync<ArgumentException>(asyncAction)`.

The string rule moves in the other direction and only bites on culture-sensitive text, where an
ordinal comparison is stricter than a culture-aware one. Where the culture-aware behavior was the
point, assert the comparison yourself with
`Assert.True(text.StartsWith(prefix, StringComparison.CurrentCulture))`.

Two distinct arrays containing `[1, 2]` pass both `Assert.Equal` and `Assert.NotEqual` here.
The first compares elements in order. The second uses the default comparer for the array itself.
Use `Assert.NotSame` for reference identity. To check for different ordered elements on 4.1.0,
use `SequenceEqual` as shown below. NextUnit 4.2.0 provides
`Assert.NotSequenceEqual(before, after)` and diagnostic `NU0025` for common migration mistakes.

In an existing project, `NU0025` defaults to Info and can be invisible in normal build output.
[Enable the warning in .editorconfig](GETTING_STARTED.md#collection-assertions) during migration.
Check `Assert.NotEqual` calls manually too. The rule covers one-dimensional arrays and `List<T>`
at the call site. Interfaces, custom collections and values typed as `object` can hide the comparison.

```csharp
using NextUnit;

public class BasketTests
{
    [Test]
    public void DiscountChangesTheLines()
    {
        int[] before = [1, 2];
        int[] after = [1, 3];

        // Assert.NotEqual would pass on any two distinct arrays, equal contents or not
        Assert.False(before.SequenceEqual(after), "The lines should have changed.");
    }
}
```

Nesting can fail the other way, loudly rather than silently. `Assert.Equal` compares inner arrays and
lists by their elements, but an inner set, dictionary or query uses its own equality, which is normally
by reference. Turn an inner query into an array or a list first. Up to 4.3.0, inner arrays and
`List<T>` were compared by reference too, so two equal `int[][]` values were reported as different.

Order is the last of it, and it decides `HashSet<T>` and `Dictionary<TKey, TValue>`. xUnit compares a
set by its members and a dictionary by its key-value pairs, both without regard to order; NextUnit
walks whatever the collection enumerates, so two sets holding the same members can be reported as
different when they enumerate in different orders. Two that happen to enumerate alike still pass,
which is what makes this one worth checking rather than assuming.

`Assert.Equivalent` covers that case: it compares contents and ignores order. It compares them with
`EqualityComparer<T>.Default` rather than with the collection's own comparer, though, so a set built
with something like `StringComparer.OrdinalIgnoreCase` is outside what it can answer -- xUnit honors
that comparer and `Assert.Equivalent` does not. Assert `SetEquals` directly when the comparer is part
of the meaning. And keep `Assert.Equivalent` away from sequences, where order is part of what you are
asserting.

`Assert.ThrowsAsync` returns a `Task<TException>` rather than the exception itself, so it has to be
awaited: an un-awaited call never observes the failure, and the test passes whatever the delegate
does.

```csharp
using NextUnit;

public class ParsingTests
{
    [Test]
    public void RejectsNonNumericInput()
    {
        var error = Assert.Throws<FormatException>(() => int.Parse("abc"));
        Assert.Equal(typeof(FormatException), error.GetType());  // Exact type, as xUnit matches
    }

    [Test]
    public async Task RejectsNonNumericInputAsync()
    {
        var error = await Assert.ThrowsAsync<FormatException>(async () =>
        {
            await Task.Yield();
            int.Parse("abc");
        });

        Assert.Contains("abc", error.Message);
    }
}
```

### Assertions Without a NextUnit Equivalent

These xUnit calls have no NextUnit counterpart. Rewrite them:

| xUnit | Rewrite as |
| ----- | ---------- |
| `Assert.ThrowsAny<T>(action)` | `Assert.Throws<T>(action)`, which accepts subtypes |
| `Assert.DoesNotContain(part, text)` for two strings | `Assert.DoesNotContainSubstring(part, text)` |
| `Record.Exception(action)`, `Record.ExceptionAsync(action)` | `Assert.RecordException(action)`, `await Assert.RecordExceptionAsync(action)` |
| `Assert.Equal(a, b, ignoreCase: true)` | `Assert.Equal(a, b, StringComparer.OrdinalIgnoreCase)` |
| `Assert.Equal(a, b, ignoreLineEndingDifferences: true)` | `Assert.Equal(a.ReplaceLineEndings(), b.ReplaceLineEndings())` |
| `Assert.Equal(a, b, (x, y) => ...)` | `Assert.Equal(a, b, EqualityComparer<T>.Create((x, y) => ...))` |
| `Assert.Superset(subset, actual)` | `Assert.Subset(subset, actual)` |
| `Assert.StrictEqual(a, b)` | `Assert.True(EqualityComparer<T>.Default.Equals(a, b))` |
| `Assert.Equivalent(a, b)` for two objects | Compare records, or assert on each property |
| `Assert.Multiple(...)` | One assertion for each behavior, or compare a projection of the whole object |
| `Assert.Raises<T>`, `Assert.PropertyChanged` | Subscribe a handler in the test and assert on what it received |

### Test Output

Replace `ITestOutputHelper` with `ITestOutput` and add `using NextUnit.Core;`. NextUnit passes it to
the constructor in the same way:

```csharp
using NextUnit;
using NextUnit.Core;

public class ImportTests(ITestOutput output)
{
    [Test]
    public void ReportsProgress() => output.WriteLine("Imported 3 rows.");
}
```

## Step 5: Parallel Execution

### xUnit Parallelization

**xUnit** (`xunit.runner.json`):

```json
{
  "parallelizeAssembly": true,
  "parallelizeTestCollections": true,
  "maxParallelThreads": 4
}
```

### NextUnit Parallelization

**NextUnit** (attribute-based):

Declare the suite-wide default once, at the top of any file in the project:
`[assembly: ParallelLimit(4)]`. Every test that declares no nearer limit then runs 4 at a time.
Classes and methods override it:

```csharp
using NextUnit;

// A class or method may declare its own, and the nearest declaration wins -- in
// either direction, so this class runs 2 at a time and one declaring 8 would run 8
[ParallelLimit(2)]
public class ResourceIntensiveTests
{
    [Test]
    public void Test1() { }

    [Test]
    public void Test2() { }
}

// Run tests serially (one at a time)
[NotInParallel]
public class SerialTests
{
    [Test]
    public void Test1() { }

    [Test]
    public void Test2() { }
}

// Declares nothing, so it inherits the assembly default of 4 -- and would be
// bounded by the processor count instead if no level declared a limit at all
public class NormalTests
{
    [Test]
    public void Test1() { }  // Runs in parallel

    [Test]
    public void Test2() { }  // Runs in parallel
}
```

The two settings are not the same shape. `maxParallelThreads` is a hard ceiling that nothing in the
suite can raise, while `[assembly: ParallelLimit]` is the default each test inherits when neither its
method nor its class declares one -- and a nearer declaration replaces it with a larger value just as
readily as with a smaller one. Migrating a suite that relied on `maxParallelThreads` to protect a
shared resource therefore means checking the class-level and method-level limits too; the assembly
value alone does not cap them.

## Step 6: Test Ordering

Use `[DependsOn]` to require completion of a prerequisite. `[ExecutionPriority]` influences scheduling
within a batch. Separate batches at the same dependency level can run in a different order, and
tests in a parallel batch can overlap.

### xUnit Test Ordering

**xUnit**:

```csharp xunit
using Xunit;

[Collection("Sequential")]
public class OrderedTests
{
    [Fact, TestPriority(1)]
    public void Test1() { }

    [Fact, TestPriority(2)]
    public void Test2() { }
}
```

### NextUnit Test Ordering

**NextUnit**:

```csharp
using NextUnit;

public class OrderedTests
{
    [Test]
    public void Test1() { }

    [Test]
    [DependsOn(nameof(Test1))]  // Explicit dependency
    public void Test2() { }

    [Test]
    [DependsOn(nameof(Test2))]
    public void Test3() { }
}

// Or use ExecutionPriority for tests without dependencies
public class PriorityOrderedTests
{
    [Test]
    [ExecutionPriority(3)]
    public void Test1() { }

    [Test]
    [ExecutionPriority(2)]
    public void Test2() { }

    [Test]
    [ExecutionPriority(1)]
    public void Test3() { }
}
```

## Common Patterns

### Setup and Teardown

**xUnit**:

```csharp xunit
using Xunit;

public class MyTests : IDisposable
{
    public MyTests()  // Constructor = Setup
    {
        // Setup before each test
    }

    public void Dispose()  // Dispose = Teardown
    {
        // Teardown after each test
    }

    [Fact]
    public void Test1() { }
}
```

**NextUnit**:

```csharp
using NextUnit;

public class MyTests
{
    [Before(LifecycleScope.Test)]
    public void Setup()
    {
        // Setup before each test
    }

    [After(LifecycleScope.Test)]
    public void Teardown()
    {
        // Teardown after each test
    }

    [Test]
    public void Test1() { }
}
```

A constructor and `Dispose` are inherited by C# itself, and NextUnit's hooks now behave the same way:
a `[Before]` or `[After]` on a base test class runs for every derived class, base first for
`[Before]` and derived first for `[After]`. Configuration attributes such as `[Timeout]` and
`[Category]` are inherited on the same nearest-declaration-wins rule. The hook has to be `public` or
`internal`, because the generated registry calls it from outside your class, so a `protected` setup
carried over from an xUnit base fixture is reported as `NEXTUNIT015` rather than silently skipped.
See [Inheritance from a base test class](GETTING_STARTED.md#inheritance-from-a-base-test-class).

`[After]` hooks do run after a failure, for every class the setup reached, derived first. Keep using
`IDisposable`/`IAsyncDisposable` all the same, which the engine runs after every attempt whatever
happened -- the same habit xUnit already gives you, and the one guarantee a failing `[After]` hook
cannot take away.

### Async Lifecycle

**xUnit**:

```csharp xunit
using Xunit;

public class AsyncTests : IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        await Task.Delay(100);
    }

    public async Task DisposeAsync()
    {
        await Task.Delay(100);
    }
}
```

**NextUnit**:

```csharp
using NextUnit;

public class AsyncTests
{
    [Before(LifecycleScope.Test)]
    public async Task InitializeAsync()
    {
        await Task.Delay(100);
    }

    [After(LifecycleScope.Test)]
    public async Task CleanupAsync()
    {
        await Task.Delay(100);
    }
}
```

## Feature Comparison

| Feature | xUnit | NextUnit |
| ------- | ----- | -------- |
| Basic Tests | `[Fact]` | `[Test]` |
| Parameterized Tests | `[Theory]` + `[InlineData]` | `[Test]` + `[Arguments]` |
| Data Sources | `[MemberData]`, `[ClassData]` | `[TestData]` |
| Skip Tests | `[Fact(Skip="...")]` | `[Skip("...")]` |
| Conditional Skip | `SkipWhen`, `SkipUnless`, custom `FactAttribute` | Custom `SkipConditionAttribute`, `Assert.SkipUnless` |
| Test Setup | Constructor or `IAsyncLifetime.InitializeAsync` | `[Before(LifecycleScope.Test)]` |
| Test Teardown | `IDisposable.Dispose` or `DisposeAsync` | `[After(LifecycleScope.Test)]` |
| Class Setup | `IClassFixture<T>` | `[Before(LifecycleScope.Class)]` |
| Collection Fixture | `ICollectionFixture<T>` | `[Before(LifecycleScope.Assembly)]` and `[After(LifecycleScope.Assembly)]` cover the whole assembly |
| Parallelization | [Collections and runner settings](https://xunit.net/docs/running-tests-in-parallel) | `[ParallelLimit]`, `[NotInParallel]` |
| Test Ordering | Custom `ITestCaseOrderer` | `[DependsOn]` for dependencies, `[ExecutionPriority]` for scheduling |
| Assertions | `Assert.*` | `Assert.*` (the calls in [Assertions That Compile Unchanged](#assertions-that-compile-unchanged) keep their shape) |
| Test Discovery | Reflection or source generation in AOT mode | Generated registry |
| Native AOT | [AOT packages for C# from version 4.0](https://xunit.net/docs/getting-started/v3/native-aot) | Supported by the standard package |

## Migration Tips

1. **Start small**: Migrate one test class at a time
2. **Run both**: Keep xUnit and NextUnit side-by-side during migration
3. **Test incrementally**: Verify each migrated class works before proceeding
4. **Use lifecycle scopes**: Map xUnit fixtures to appropriate NextUnit scopes
5. **Embrace parallel execution**: Most tests should run in parallel
6. **Add dependencies**: Use `[DependsOn]` for integration test ordering

## Troubleshooting

### "Test not discovered"

- Ensure `[Test]` attribute is applied
- Verify the `NextUnit` package reference is present. It supplies the source generator that builds
  the test registry, and it registers NextUnit with the entry point
  `Microsoft.Testing.Platform.MSBuild` generates, so there is no `Program.cs` to write or check.
- If you kept an entry point of your own from the xUnit project, make sure it calls
  `builder.AddNextUnit()`.

### "Tests run in wrong order"

- Add `[DependsOn(nameof(OtherTest))]` for explicit ordering
- Use `[NotInParallel]` if tests must run serially

### "Shared state issues"

- Use `[NotInParallel("key")]` for tests that modify the same state
- Use `[NotInParallel]` without a key for a collection with `DisableParallelization = true`
- Consider class-scoped or assembly-scoped lifecycle for expensive setup

## Getting Help

If you encounter issues during migration:

1. Check the [Best Practices Guide](BEST_PRACTICES.md)
2. Review [Sample Tests](../samples/NextUnit.SampleTests)
3. Open an issue: <https://github.com/crane-valley/NextUnit/issues>

Welcome to NextUnit!
