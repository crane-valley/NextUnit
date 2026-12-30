using Microsoft.CodeAnalysis;
using NextUnit.Internal;

namespace NextUnit.Generator.Tests;

/// <summary>
/// Pins how <c>[ParallelLimit]</c> reaches the generated registry, including the
/// method-over-class-over-assembly precedence.
/// </summary>
/// <remarks>
/// Asserted line by line rather than with a full snapshot baseline, matching
/// <see cref="CultureEmissionTests"/>: the emission is a single descriptor field, and the existing
/// snapshots already pin the surrounding descriptor.
/// </remarks>
public class ParallelLimitEmissionTests
{
    [Fact]
    public async Task AssemblyParallelLimit_AppliesWhenNothingNearerDeclaresOneAsync()
    {
        var cases = await GenerateCasesAsync("""
            using NextUnit;

            [assembly: ParallelLimit(4)]

            namespace TestProject;

            public class ThrottledTests
            {
                [Test]
                public void First()
                {
                }

                [Test]
                public void Second()
                {
                }
            }
            """);

        Assert.Equal(new int?[] { 4, 4 }, cases.Select(static test => test.Parallel.ParallelLimit).ToArray());
    }

    [Fact]
    public async Task ClassParallelLimit_OverridesTheAssemblyLimitAsync()
    {
        var cases = await GenerateCasesAsync("""
            using NextUnit;

            [assembly: ParallelLimit(4)]

            namespace TestProject;

            [ParallelLimit(2)]
            public class ThrottledTests
            {
                [Test]
                public void Overriding()
                {
                }
            }
            """);

        Assert.Equal(2, cases.Single().Parallel.ParallelLimit);
    }

    [Fact]
    public async Task MethodParallelLimit_OverridesTheClassAndAssemblyLimitsAsync()
    {
        var cases = await GenerateCasesAsync("""
            using NextUnit;

            [assembly: ParallelLimit(4)]

            namespace TestProject;

            [ParallelLimit(2)]
            public class ThrottledTests
            {
                [Test]
                [ParallelLimit(1)]
                public void Overriding()
                {
                }
            }
            """);

        Assert.Equal(1, cases.Single().Parallel.ParallelLimit);
    }

    /// <summary>
    /// A class-level limit still reaches every test in the class, and a suite that declares nothing
    /// still emits no limit, so the scheduler keeps falling back to the processor count.
    /// </summary>
    [Fact]
    public async Task WithoutAnAssemblyLimit_ClassAndAbsentDeclarationsAreUnchangedAsync()
    {
        var cases = await GenerateCasesAsync("""
            using NextUnit;

            namespace TestProject;

            [ParallelLimit(2)]
            public class ThrottledTests
            {
                [Test]
                public void Throttled()
                {
                }
            }

            public class PlainTests
            {
                [Test]
                public void Unbounded()
                {
                }
            }
            """);

        Assert.Equal(
            new[] { "TestProject.PlainTests.Unbounded|", "TestProject.ThrottledTests.Throttled|2" },
            cases.Select(static test => $"{test.Id.Value}|{test.Parallel.ParallelLimit}").ToArray());
    }

    /// <summary>
    /// NU0019 rejects a non-positive limit at build time, so a suppressed error is the only way one
    /// reaches the generator. It must not be carried into the descriptor: 0 and anything below -1
    /// throw from <c>ParallelOptions.MaxDegreeOfParallelism</c> and abort the whole run, and -1
    /// silently means the processor count.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-2)]
    public async Task NonPositiveAssemblyLimit_EmitsNoLimitAsync(int limit)
    {
        var cases = await GenerateCasesAsync($$"""
            using NextUnit;

            [assembly: ParallelLimit({{limit}})]

            namespace TestProject;

            public class ThrottledTests
            {
                [Test]
                public void Unbounded()
                {
                }
            }
            """);

        Assert.Null(cases.Single().Parallel.ParallelLimit);
    }

    /// <summary>
    /// An unusable value reads as "this level declared nothing", so the enclosing declaration still
    /// applies - the same reading <c>GetCultureNameFromSymbol</c> takes for a suppressed null name.
    /// </summary>
    [Fact]
    public async Task NonPositiveClassLimit_FallsBackToTheAssemblyLimitAsync()
    {
        var cases = await GenerateCasesAsync("""
            using NextUnit;

            [assembly: ParallelLimit(4)]

            namespace TestProject;

            [ParallelLimit(0)]
            public class ThrottledTests
            {
                [Test]
                public void Inheriting()
                {
                }
            }
            """);

        Assert.Equal(4, cases.Single().Parallel.ParallelLimit);
    }

    private static async Task<TestCaseDescriptor[]> GenerateCasesAsync(string source)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source,
            OutputKind.DynamicallyLinkedLibrary,
            cancellationToken);
        var driver = GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false)
            .RunGenerators(compilation, cancellationToken);

        return GeneratorDriverHarness.ReadPlan(driver.GetRunResult().Results.Single().GeneratedSources
            .Single(static generated => generated.HintName == "GeneratedTestRegistry.g.cs")
            .SourceText
            .ToString());
    }
}
