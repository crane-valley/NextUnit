using Microsoft.CodeAnalysis;

namespace NextUnit.Generator.Tests;

public class InheritedAttributeEmissionTests
{
    [Fact]
    public async Task ConfigurationAttributesOnABaseClass_ReachTheDerivedTestAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            [Timeout(1234)]
            [Retry(3)]
            [Category("Integration")]
            [Tag("slow")]
            [ExecutionPriority(7)]
            [ParallelGroup("db")]
            [NotInParallel]
            [Flaky("shared database")]
            [Culture("ja-JP")]
            public class BaseTests
            {
            }

            public class DerivedTests : BaseTests
            {
                [Test]
                public void Run() { }
            }
            """);

        var test = GeneratorDriverHarness.ReadPlan(registry).Single();
        Assert.Equal(1234, test.TimeoutMs);
        Assert.Equal(3, test.Retry.Count);
        Assert.Equal(new[] { "Integration" }, test.Categories);
        Assert.Equal(new[] { "slow" }, test.Tags);
        Assert.Equal(7, test.Priority);
        Assert.Equal("db", test.Parallel.ParallelGroup);
        Assert.True(test.Parallel.NotInParallel);
        Assert.True(test.Retry.IsFlaky);
        Assert.Equal("shared database", test.Retry.FlakyReason);
        Assert.Equal("ja-JP", test.Culture.CultureName);
    }

    [Fact]
    public async Task NearestDeclarationWins_AcrossTheWholeBaseChainAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            [Timeout(1000)]
            public class RootTests
            {
            }

            [Timeout(2000)]
            public class MiddleTests : RootTests
            {
            }

            public class LeafTests : MiddleTests
            {
                [Test]
                public void Run() { }
            }
            """);

        Assert.Equal(2000, GeneratorDriverHarness.ReadPlan(registry).Single().TimeoutMs);
    }

    [Fact]
    public async Task OverriddenMethodDeclaration_IsInheritedAndLosesToTheOverrideAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                [Test]
                [Timeout(1000)]
                [Category("FromBase")]
                public virtual void Run() { }
            }

            public class DerivedTests : BaseTests
            {
                [Test]
                [Timeout(2000)]
                public override void Run() { }
            }
            """);

        var test = GeneratorDriverHarness.ReadPlan(registry)
            .Single(static test => test.Id.Value == "TestProject.DerivedTests.Run");
        Assert.Equal(2000, test.TimeoutMs);
        Assert.Equal(new[] { "FromBase" }, test.Categories);
    }

    [Fact]
    public async Task CategoriesAccumulateAcrossEveryLevel_AndKeepDuplicatesAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            [Category("Shared")]
            public class BaseTests
            {
            }

            [Category("Shared")]
            [Category("Derived")]
            public class DerivedTests : BaseTests
            {
                [Test]
                [Category("Method")]
                public void Run() { }
            }
            """);

        Assert.Equal(
            new[] { "Method", "Shared", "Derived", "Shared" },
            GeneratorDriverHarness.ReadPlan(registry).Single().Categories);
    }

    [Fact]
    public async Task TestSetAttributes_AreNotInheritedAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                [Test]
                [Skip("base only")]
                [DisplayName("Base name")]
                public virtual void Run() { }
            }

            public class DerivedTests : BaseTests
            {
                [Test]
                public override void Run() { }
            }
            """);

        Assert.Equal(
            new[] { "TestProject.BaseTests.Run|True|Base name", "TestProject.DerivedTests.Run|False|" },
            GeneratorDriverHarness.ReadPlan(registry)
                .Select(static test => $"{test.Id.Value}|{test.IsSkipped}|{test.CustomDisplayNameTemplate}").ToArray());
    }

    [Fact]
    public async Task TestAttributeItself_IsNotInheritedAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                [Test]
                public virtual void Run() { }
            }

            public class DerivedTests : BaseTests
            {
                public override void Run() { }
            }
            """);

        Assert.Equal("TestProject.BaseTests.Run", GeneratorDriverHarness.ReadPlan(registry).Single().Id.Value);
    }

    [Fact]
    public async Task DependsOnIsNotInherited_BecauseItsIdsAreTypeQualifiedAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                [Test]
                public void First() { }

                [Test]
                [DependsOn(nameof(First))]
                public virtual void Second() { }
            }

            public class DerivedTests : BaseTests
            {
                [Test]
                public override void Second() { }
            }
            """);

        Assert.Equal(
            new[]
            {
                "TestProject.BaseTests.First|0", "TestProject.BaseTests.Second|1", "TestProject.DerivedTests.Second|0",
            },
            GeneratorDriverHarness.ReadPlan(registry)
                .Select(static test => $"{test.Id.Value}|{test.DependencyInfos.Count}").ToArray());
    }

    [Fact]
    public async Task InheritedRetryPolicyTheRegistryCannotName_ReportsNextUnit015Async()
    {
        var fixtureLibrary = await CompileLibraryAsync("Fixtures", """
            using NextUnit;

            namespace Fixtures;

            internal sealed class HiddenPolicy : IRetryPolicy
            {
                public System.Threading.Tasks.ValueTask<bool> ShouldRetryAsync(RetryContext context) =>
                    new System.Threading.Tasks.ValueTask<bool>(true);
            }

            [Retry<HiddenPolicy>(2)]
            public class SharedFixture
            {
            }
            """);

        var (registry, diagnostics) = await GenerateWithDiagnosticsAsync("""
            using Fixtures;
            using NextUnit;

            namespace TestProject;

            public class DerivedTests : SharedFixture
            {
                [Test]
                public void Run() { }
            }
            """,
            fixtureLibrary);

        Assert.True(diagnostics.Any(static diagnostic => diagnostic.Id == "NEXTUNIT016"), FormatIds(diagnostics));
        Assert.False(registry.Contains("HiddenPolicy", StringComparison.Ordinal), "the unreachable policy must not be emitted");
    }

    [Fact]
    public async Task DirectlyAppliedFormatterTheRegistryCannotName_ReportsNextUnit015Async()
    {
        var (registry, diagnostics) = await GenerateWithDiagnosticsAsync("""
            using NextUnit;

            namespace TestProject;

            public class OwnTests
            {
                private sealed class HiddenFormatter : IDisplayNameFormatter
                {
                    public string Format(DisplayNameContext context) => context.MethodName;
                }

                [Test]
                [DisplayNameFormatter(typeof(HiddenFormatter))]
                public void Run() { }
            }
            """);

        Assert.True(diagnostics.Any(static diagnostic => diagnostic.Id == "NEXTUNIT016"), FormatIds(diagnostics));
        Assert.False(registry.Contains("HiddenFormatter", StringComparison.Ordinal), "the unreachable formatter must not be emitted");
    }

    [Fact]
    public async Task GenericFormatterTheRegistryCannotName_ReportsNextUnit015Async()
    {
        var (_, diagnostics) = await GenerateWithDiagnosticsAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                protected sealed class HiddenFormatter : IDisplayNameFormatter
                {
                    public string Format(DisplayNameContext context) => context.MethodName;
                }
            }

            public class DerivedTests : BaseTests
            {
                [Test]
                [DisplayNameFormatter<HiddenFormatter>]
                public void Run() { }
            }
            """);

        Assert.True(diagnostics.Any(static diagnostic => diagnostic.Id == "NEXTUNIT016"), FormatIds(diagnostics));
    }

    [Fact]
    public async Task ReachableInheritedFormatter_IsEmittedAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public sealed class UpperCaseFormatter : IDisplayNameFormatter
            {
                public string Format(DisplayNameContext context) => context.MethodName;
            }

            [DisplayNameFormatter<UpperCaseFormatter>]
            public class BaseTests
            {
            }

            public class DerivedTests : BaseTests
            {
                [Test]
                public void Run() { }
            }
            """);

        Assert.Contains("0 => typeof(global::TestProject.UpperCaseFormatter),", registry);
        Assert.NotNull(GeneratorDriverHarness.ReadPlan(registry).Single().DisplayNameFormatterType);
    }

    [Fact]
    public async Task DirectlyAppliedRetryPolicyTheRegistryCannotName_IsStillEmittedAsync()
    {
        var (registry, diagnostics) = await GenerateWithDiagnosticsAsync("""
            using NextUnit;

            namespace TestProject;

            public class OwnTests
            {
                private sealed class HiddenPolicy : IRetryPolicy
                {
                    public System.Threading.Tasks.ValueTask<bool> ShouldRetryAsync(RetryContext context) =>
                        new System.Threading.Tasks.ValueTask<bool>(true);
                }

                [Test]
                [Retry<HiddenPolicy>(2)]
                public void Run() { }
            }
            """);

        // Dropping the policy would turn a suppressed NU0016 into a silent switch to default retries.
        Assert.Contains("HiddenPolicy", registry);
        Assert.False(
            diagnostics.Any(static diagnostic => diagnostic.Id == "NEXTUNIT016"),
            FormatIds(diagnostics));
    }

    [Fact]
    public async Task InheritedRetryPolicyReachableOnlyThroughAnExternAlias_ReportsNextUnit015Async()
    {
        var fixtureLibrary = await CompileLibraryAsync("Fixtures", """
            using NextUnit;

            namespace Fixtures;

            public sealed class AliasedPolicy : IRetryPolicy
            {
                public System.Threading.Tasks.ValueTask<bool> ShouldRetryAsync(RetryContext context) =>
                    new System.Threading.Tasks.ValueTask<bool>(true);
            }
            """,
            alias: "fixtures");

        var (registry, diagnostics) = await GenerateWithDiagnosticsAsync("""
            extern alias fixtures;
            using NextUnit;

            namespace TestProject;

            [Retry<fixtures::Fixtures.AliasedPolicy>(2)]
            public class BaseTests
            {
            }

            public class DerivedTests : BaseTests
            {
                [Test]
                public void Run() { }
            }
            """,
            fixtureLibrary);

        Assert.True(diagnostics.Any(static diagnostic => diagnostic.Id == "NEXTUNIT016"), FormatIds(diagnostics));
        Assert.False(registry.Contains("AliasedPolicy", StringComparison.Ordinal), "the unnameable policy must not be emitted");
    }

    [Fact]
    public async Task InheritedFormatterReachableOnlyThroughAnExternAlias_ReportsNextUnit015Async()
    {
        var fixtureLibrary = await CompileLibraryAsync("Fixtures", """
            using NextUnit;

            namespace Fixtures;

            public sealed class AliasedFormatter : IDisplayNameFormatter
            {
                public string Format(DisplayNameContext context) => context.MethodName;
            }
            """,
            alias: "fixtures");

        var (registry, diagnostics) = await GenerateWithDiagnosticsAsync("""
            extern alias fixtures;
            using NextUnit;

            namespace TestProject;

            [DisplayNameFormatter<fixtures::Fixtures.AliasedFormatter>]
            public class BaseTests
            {
            }

            public class DerivedTests : BaseTests
            {
                [Test]
                public void Run() { }
            }
            """,
            fixtureLibrary);

        Assert.True(diagnostics.Any(static diagnostic => diagnostic.Id == "NEXTUNIT016"), FormatIds(diagnostics));
        Assert.False(registry.Contains("AliasedFormatter", StringComparison.Ordinal), "the unnameable formatter must not be emitted");
    }

    [Fact]
    public async Task ATypeThatMerelyLooksLikeTheGenericFormatterAttribute_IsNotReadAsOneAsync()
    {
        var registry = await GenerateAsync("""
            using System;

            namespace NextUnit
            {
                public static class Lookalike
                {
                    public sealed class DisplayNameFormatterAttribute<T> : Attribute
                    {
                    }
                }
            }

            namespace TestProject
            {
                using NextUnit;

                public sealed class NotAFormatter
                {
                }

                public class OwnTests
                {
                    [Test]
                    [Lookalike.DisplayNameFormatter<NotAFormatter>]
                    public void Run() { }
                }
            }
            """);

        Assert.Null(GeneratorDriverHarness.ReadPlan(registry).Single().DisplayNameFormatterType);
    }

    [Fact]
    public async Task AMethodThatNamesItself_KeepsThatNameOverAnInheritedFormatterAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public sealed class UpperCaseFormatter : IDisplayNameFormatter
            {
                public string Format(DisplayNameContext context) => context.MethodName;
            }

            [DisplayNameFormatter<UpperCaseFormatter>]
            public class BaseTests
            {
            }

            public class DerivedTests : BaseTests
            {
                [Test]
                [DisplayName("Reads an order")]
                public void Named() { }

                [Test]
                public void Unnamed() { }
            }
            """);

        var cases = GeneratorDriverHarness.ReadPlan(registry);
        Assert.Equal("Reads an order", cases[0].CustomDisplayNameTemplate);
        Assert.Null(cases[0].DisplayNameFormatterType);
        Assert.Null(cases[1].CustomDisplayNameTemplate);
        Assert.NotNull(cases[1].DisplayNameFormatterType);
    }

    [Fact]
    public async Task AStaticTestInAClassThatCannotBeConstructed_FailsWithTheReasonAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public abstract class FixtureBase
            {
                [Before(LifecycleScope.Test)]
                public void Setup() { }
            }

            public abstract class StaticTests : FixtureBase
            {
                [Test]
                public static void Run() { }
            }
            """);

        Assert.Contains("is abstract and cannot be instantiated", registry);
        Assert.False(
            registry.Contains("new global::TestProject.StaticTests()", StringComparison.Ordinal),
            "an abstract class must not be constructed");
    }

    [Fact]
    public async Task AStaticTestInAClassWithNoPublicConstructor_FailsWithTheReasonAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public class FixtureBase
            {
                [Before(LifecycleScope.Test)]
                public void Setup() { }
            }

            public sealed class SealedStaticTests : FixtureBase
            {
                private SealedStaticTests() { }

                [Test]
                public static void Run() { }
            }
            """);

        Assert.Contains("has no public constructor that NextUnit can call", registry);
    }

    private static string FormatIds(IReadOnlyList<Diagnostic> diagnostics) =>
        $"reported: {string.Join(", ", diagnostics.Select(static diagnostic => diagnostic.Id))}";

    private static async Task<string> GenerateAsync(string source, params MetadataReference[] references) =>
        (await GenerateWithDiagnosticsAsync(source, references)).Registry;

    private static async Task<(string Registry, IReadOnlyList<Diagnostic> Diagnostics)> GenerateWithDiagnosticsAsync(
        string source,
        params MetadataReference[] references)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source,
            OutputKind.DynamicallyLinkedLibrary,
            cancellationToken,
            extraReferences: references);

        var result = GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false)
            .RunGenerators(compilation, cancellationToken)
            .GetRunResult();

        var registry = result.Results.Single().GeneratedSources
            .Single(static generated => generated.HintName == "GeneratedTestRegistry.g.cs")
            .SourceText
            .ToString();

        return (registry, result.Diagnostics);
    }

    private static async Task<MetadataReference> CompileLibraryAsync(
        string assemblyName,
        string source,
        string? alias = null)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source,
            OutputKind.DynamicallyLinkedLibrary,
            cancellationToken,
            extraReferences: null,
            assemblyName: assemblyName);

        Assert.Empty(compilation
            .GetDiagnostics(cancellationToken)
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(static diagnostic => diagnostic.ToString())
            .ToList());

        return alias is null
            ? compilation.ToMetadataReference()
            : compilation.ToMetadataReference(ImmutableArray.Create(alias));
    }
}
