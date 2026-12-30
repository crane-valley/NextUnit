using Microsoft.CodeAnalysis;
using NextUnit.Internal;

namespace NextUnit.Generator.Tests;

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
