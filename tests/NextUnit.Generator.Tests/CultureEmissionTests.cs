using Microsoft.CodeAnalysis;
using NextUnit.Internal;

namespace NextUnit.Generator.Tests;

/// <summary>
/// Pins how <c>[Culture]</c>, <c>[UICulture]</c>, and <c>[InvariantCulture]</c> reach the generated
/// registry, including the per-axis method-over-class-over-assembly precedence.
/// </summary>
public class CultureEmissionTests
{
    [Fact]
    public async Task MethodCulture_EmitsTheDeclaredNameAsync()
    {
        var cases = await GenerateCasesAsync("""
            using NextUnit;

            namespace TestProject;

            public class CultureTests
            {
                [Test]
                [Culture("ja-JP")]
                public void Formats()
                {
                }
            }
            """);

        var culture = cases.Single().Culture;
        Assert.Equal("ja-JP", culture.CultureName);
        Assert.Null(culture.UICultureName);
    }

    [Fact]
    public async Task NoCulture_EmitsNothingAsync()
    {
        var cases = await GenerateCasesAsync("""
            using NextUnit;

            namespace TestProject;

            public class CultureTests
            {
                [Test]
                public void Plain()
                {
                }
            }
            """);

        Xunit.Assert.Same(TestCultureInfo.None, cases.Single().Culture);
    }

    [Fact]
    public async Task InvariantCulture_EmitsTheEmptyNameOnBothAxesAsync()
    {
        var cases = await GenerateCasesAsync("""
            using NextUnit;

            namespace TestProject;

            public class CultureTests
            {
                [Test]
                [InvariantCulture]
                public void Formats()
                {
                }
            }
            """);

        var culture = cases.Single().Culture;
        Assert.Equal("", culture.CultureName);
        Assert.Equal("", culture.UICultureName);
    }

    /// <summary>
    /// The shorthand supplies only the axis left unspecified, so this means invariant formatting with
    /// Japanese resources rather than a conflict.
    /// </summary>
    [Fact]
    public async Task InvariantCultureWithExplicitUICulture_KeepsTheExplicitAxisAsync()
    {
        var cases = await GenerateCasesAsync("""
            using NextUnit;

            namespace TestProject;

            public class CultureTests
            {
                [Test]
                [InvariantCulture]
                [UICulture("ja-JP")]
                public void Formats()
                {
                }
            }
            """);

        var culture = cases.Single().Culture;
        Assert.Equal("", culture.CultureName);
        Assert.Equal("ja-JP", culture.UICultureName);
    }

    [Fact]
    public async Task ClassCulture_AppliesToEveryTestInTheClassAsync()
    {
        var cases = await GenerateCasesAsync("""
            using NextUnit;

            namespace TestProject;

            [Culture("de-DE")]
            public class CultureTests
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

        Assert.Equal(new[] { "de-DE", "de-DE" }, cases.Select(static test => test.Culture.CultureName).ToArray());
    }

    [Fact]
    public async Task MethodCulture_OverridesTheClassCultureAsync()
    {
        var cases = await GenerateCasesAsync("""
            using NextUnit;

            namespace TestProject;

            [Culture("de-DE")]
            public class CultureTests
            {
                [Test]
                [Culture("ja-JP")]
                public void Overriding()
                {
                }
            }
            """);

        Assert.Equal("ja-JP", cases.Single().Culture.CultureName);
    }

    [Fact]
    public async Task AssemblyCulture_AppliesWhenNothingNearerDeclaresOneAsync()
    {
        var cases = await GenerateCasesAsync("""
            using NextUnit;

            [assembly: Culture("de-DE")]

            namespace TestProject;

            public class CultureTests
            {
                [Test]
                public void Inheriting()
                {
                }
            }
            """);

        Assert.Equal("de-DE", cases.Single().Culture.CultureName);
    }

    /// <summary>
    /// The two axes resolve independently, so overriding one at a nearer level leaves the other
    /// inherited rather than cleared.
    /// </summary>
    [Fact]
    public async Task AxesResolveIndependentlyAcrossLevelsAsync()
    {
        var cases = await GenerateCasesAsync("""
            using NextUnit;

            [assembly: UICulture("fr-FR")]

            namespace TestProject;

            [Culture("de-DE")]
            public class CultureTests
            {
                [Test]
                [Culture("ja-JP")]
                public void Mixed()
                {
                }
            }
            """);

        var culture = cases.Single().Culture;
        Assert.Equal("ja-JP", culture.CultureName);
        Assert.Equal("fr-FR", culture.UICultureName);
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
