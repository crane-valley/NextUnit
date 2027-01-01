# Class Library Testing Sample

This sample demonstrates how to use **NextUnit** to test a .NET class library.
It showcases common testing patterns and NextUnit features for testing business logic.

## Project Structure

```text
ClassLibrary.Sample/          # The class library being tested
├── Calculator.cs             # Basic arithmetic operations
├── StringHelpers.cs          # String manipulation utilities
└── OrderProcessor.cs         # E-commerce order processing logic

ClassLibrary.Sample.Tests/    # NextUnit test project
├── CalculatorTests.cs        # Tests for Calculator class
├── StringHelpersTests.cs     # Tests for StringHelpers class
└── OrderProcessorTests.cs    # Tests for OrderProcessor class
```

## Features Demonstrated

### 1. Basic Test Structure

```csharp
[Test]
public void Add_TwoPositiveNumbers_ReturnsSum()
{
    // Arrange
    double a = 5;
    double b = 3;

    // Act
    double result = _calculator.Add(a, b);

    // Assert
    Assert.Equal(8, result);
}
```

### 2. Exception Testing

```csharp
[Test]
public void Divide_ByZero_ThrowsDivideByZeroException()
{
    var ex = Assert.Throws<DivideByZeroException>(() => _calculator.Divide(10, 0));
    Assert.Contains("Cannot divide by zero", ex.Message);
}
```

### 3. Floating-Point Precision Comparisons

```csharp
[Test]
public void Divide_SmallNumbers_UsesPrecisionComparison()
{
    double result = _calculator.Divide(1, 3);
    Assert.Equal(0.333333, result, precision: 5); // Compare with 5 decimal places
}
```

### 4. Parameterized Tests with TestData

`[TestData]` names a member that supplies the rows. For inline values, use `[Arguments]` instead:

```csharp
public static IEnumerable<object[]> ReverseTestCases()
{
    yield return new object[] { "hello", "olleh" };
    yield return new object[] { "NextUnit", "tinUtxeN" };
    yield return new object[] { "a", "a" };
}

[Test]
[TestData(nameof(ReverseTestCases))]
public void Reverse_VariousInputs_ReturnsExpectedOutput(string input, string expected)
{
    string result = StringHelpers.Reverse(input);
    Assert.Equal(expected, result);
}
```

### 5. Business Logic Testing

The `OrderProcessorTests` class demonstrates:

- Validating complex business rules
- Testing object properties and calculations
- Testing conditional logic (coupons, shipping)
- Testing collections and aggregations

### 6. Collection Assertions

```csharp
[Test]
public void ValidateOrder_ValidOrder_ReturnsValid()
{
    var result = _processor.ValidateOrder(order);
    
    Assert.True(result.IsValid);
    Assert.Empty(result.Errors);
}
```

## Running the Tests

### Build and Run All Tests

```bash
# From the repository root
cd samples/ClassLibrary.Sample.Tests/ClassLibrary.Sample.Tests
dotnet test
```

### Run Specific Tests

`--test-class` matches the class name. `--test-name` matches the test's display name, which defaults
to the method name:

```bash
# Run the tests of one class
dotnet test --test-class CalculatorTests

# Run only the Add tests
dotnet test --test-name "Add_*"

# Run only tests with "Coupon" in the name
dotnet test --test-name "*Coupon*"
```

### Run with Filters

```bash
# Run tests by category (if you add [Category("Fast")] attributes)
dotnet test --category Fast

# Exclude slow tests
dotnet test --exclude-category Slow
```

## Project Setup

### 1. Create the Class Library

```bash
dotnet new classlib -n ClassLibrary.Sample -f net10.0
```

### 2. Create the Test Project

In the same parent directory, create a test project with the NextUnit template.
It enables `ImplicitUsings` and `Nullable` and supplies the test entry point.
Keep `Program.cs` out of the test project. If you started from `dotnet new console`,
delete its generated `Program.cs` or the application may just print `Hello, World!` and exit successfully.

```bash
dotnet new install NextUnit.Templates
dotnet new nextunit -n ClassLibrary.Sample.Tests
dotnet add ClassLibrary.Sample.Tests reference ClassLibrary.Sample/ClassLibrary.Sample.csproj
```

### 3. Run the Sample Tests

Copy the C# files from [the application](../ClassLibrary.Sample/ClassLibrary.Sample/) into `ClassLibrary.Sample/`,
replacing any generated application code. Replace `ClassLibrary.Sample.Tests/UnitTest1.cs` with the
[test files](ClassLibrary.Sample.Tests/) in this sample. Keep the generated project files.

```bash
dotnet run --project ClassLibrary.Sample.Tests -- --list-tests
dotnet run --project ClassLibrary.Sample.Tests -- --minimum-expected-tests 1
```

Check that the list includes `Add_TwoPositiveNumbers_ReturnsSum` and that the test summary reports passing tests.

For manual setup in a standalone test project, keep implicit usings and nullable reference types
enabled and use this single package reference inside an `ItemGroup`:

```xml
<PackageReference Include="NextUnit" Version="4.2.0" />
```

## Test Naming Conventions

This sample follows the pattern: `MethodName_Scenario_ExpectedResult`

Examples:

- `Add_TwoPositiveNumbers_ReturnsSum`
- `Divide_ByZero_ThrowsDivideByZeroException`
- `ApplyCoupon_ValidCoupon_AppliesDiscount`

This makes tests self-documenting and easy to understand.

## Best Practices Demonstrated

1. **Arrange-Act-Assert (AAA) Pattern**: Tests are organized into three clear sections
2. **Single Responsibility**: Each test validates one behavior
3. **Descriptive Names**: Test names clearly describe what is being tested
4. **Setup Reuse**: Use readonly fields for common test fixtures
5. **Parameterized Tests**: Use `[TestData]` for testing multiple inputs
6. **Exception Testing**: Use `Assert.Throws<T>()` for exception scenarios
7. **Precision Comparisons**: Use `precision` parameter for floating-point tests

## Common NextUnit Assertions Used

| Assertion | Purpose | Example |
| --------- | ------- | ------- |
| `Assert.Equal(expected, actual)` | Equality comparison | `Assert.Equal(8, result)` |
| `Assert.Equal(expected, actual, precision)` | Floating-point equality | `Assert.Equal(0.333, result, 3)` |
| `Assert.True(condition)` | Boolean true | `Assert.True(result.IsValid)` |
| `Assert.False(condition)` | Boolean false | `Assert.False(result.HasErrors)` |
| `Assert.Null(value)` | Null check | `Assert.Null(order.CouponCode)` |
| `Assert.Empty(collection)` | Empty collection | `Assert.Empty(result.Errors)` |
| `Assert.Contains(expected, actual)` | String/collection contains | `Assert.Contains("error", message)` |
| `Assert.Throws<T>(action)` | Exception throwing | `Assert.Throws<ArgumentException>(...)` |

## Learn More

- [NextUnit Documentation](../../docs/GETTING_STARTED.md)
- [Best Practices Guide](../../docs/BEST_PRACTICES.md)
- [Migration from xUnit](../../docs/MIGRATION_FROM_XUNIT.md)

## Related Samples

- [Console Application Testing](../Console.Sample.Tests/) - Testing console apps
- [NextUnit Feature Showcase](../NextUnit.SampleTests/) - Comprehensive feature demonstrations
