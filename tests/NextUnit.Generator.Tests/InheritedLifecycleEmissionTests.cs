using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace NextUnit.Generator.Tests;

public class InheritedLifecycleEmissionTests
{
    [Fact]
    public async Task BaseHooks_RunBeforeDerivedHooks_AndTearDownInReverseAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                [Before(LifecycleScope.Test)]
                public void BaseBefore() { }

                [After(LifecycleScope.Test)]
                public void BaseAfter() { }
            }

            public class DerivedTests : BaseTests
            {
                [Before(LifecycleScope.Test)]
                public void DerivedBefore() { }

                [After(LifecycleScope.Test)]
                public void DerivedAfter() { }

                [Test]
                public void Run() { }
            }
            """);

        AssertOrder(registry, "BeforeTestMethods", "BaseBefore", "DerivedBefore");
        AssertOrder(registry, "AfterTestMethods", "DerivedAfter", "BaseAfter");
    }

    [Fact]
    public async Task SeveralHooksInOneClass_KeepDeclarationOrderInBothDirectionsAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                [After(LifecycleScope.Test)]
                public void BaseFirst() { }

                [After(LifecycleScope.Test)]
                public void BaseSecond() { }
            }

            public class DerivedTests : BaseTests
            {
                [After(LifecycleScope.Test)]
                public void DerivedFirst() { }

                [After(LifecycleScope.Test)]
                public void DerivedSecond() { }

                [Test]
                public void Run() { }
            }
            """);

        AssertOrder(registry, "AfterTestMethods", "DerivedFirst", "DerivedSecond", "BaseFirst", "BaseSecond");
    }

    [Fact]
    public async Task OverriddenHook_IsEmittedOnceFromTheBaseSlotAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                [Before(LifecycleScope.Test)]
                public virtual void Setup() { }
            }

            public class DerivedTests : BaseTests
            {
                [Before(LifecycleScope.Test)]
                public override void Setup() { }

                [Before(LifecycleScope.Test)]
                public void ExtraSetup() { }

                [Test]
                public void Run() { }
            }
            """);

        Assert.Equal(1, Occurrences(registry, ".Setup()"));
        AssertOrder(registry, "BeforeTestMethods", "Setup", "ExtraSetup");
        Assert.Contains("((global::TestProject.BaseTests)instance).Setup()", registry);
    }

    [Fact]
    public async Task UnannotatedOverride_RunsTheDerivedBodyFromTheBaseDeclarationAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                [Before(LifecycleScope.Test)]
                public virtual void Setup() { }
            }

            public class DerivedTests : BaseTests
            {
                public override void Setup() { }

                [Test]
                public void Run() { }
            }
            """);

        Assert.Equal(1, Occurrences(registry, ".Setup()"));
        Assert.Contains("((global::TestProject.BaseTests)instance).Setup()", registry);
    }

    [Fact]
    public async Task HiddenHook_IsASecondHookRatherThanAReplacementAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                [Before(LifecycleScope.Test)]
                public void Setup() { }
            }

            public class DerivedTests : BaseTests
            {
                [Before(LifecycleScope.Test)]
                public new void Setup() { }

                [Test]
                public void Run() { }
            }
            """);

        Assert.Contains("((global::TestProject.BaseTests)instance).Setup()", registry);
        Assert.Contains("((global::TestProject.DerivedTests)instance).Setup()", registry);
    }

    [Fact]
    public async Task UnannotatedHidingMethod_DoesNotCaptureTheBaseHookCallAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                [Before(LifecycleScope.Test)]
                public void Setup() { }
            }

            public class DerivedTests : BaseTests
            {
                public new void Setup() { }

                [Test]
                public void Run() { }
            }
            """);

        Assert.Contains("((global::TestProject.BaseTests)instance).Setup()", registry);
        Assert.False(registry.Contains("((global::TestProject.DerivedTests)instance).Setup()", StringComparison.Ordinal), "((global::TestProject.DerivedTests)instance).Setup()" + " must not be emitted");
    }

    [Fact]
    public async Task HookOverloads_AreBothEmittedAsync()
    {
        var registry = await GenerateAsync("""
            using System.Threading;
            using System.Threading.Tasks;
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                [Before(LifecycleScope.Test)]
                public void Setup() { }
            }

            public class DerivedTests : BaseTests
            {
                [Before(LifecycleScope.Test)]
                public Task Setup(CancellationToken token) => Task.CompletedTask;

                [Test]
                public void Run() { }
            }
            """);

        Assert.Contains("((global::TestProject.BaseTests)instance).Setup()", registry);
        Assert.Contains("((global::TestProject.DerivedTests)instance).Setup(ct)", registry);
    }

    [Fact]
    public async Task OverrideDeclaringADifferentScope_KeepsBothScopesAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                [Before(LifecycleScope.Test)]
                public virtual void Setup() { }
            }

            public class DerivedTests : BaseTests
            {
                [Before(LifecycleScope.Class)]
                public override void Setup() { }

                [Test]
                public void Run() { }
            }
            """);

        AssertOrder(registry, "BeforeTestMethods", "Setup");
        AssertOrder(registry, "BeforeClassMethods", "Setup");
    }

    [Fact]
    public async Task GenericBaseClass_IsCastToItsConstructedFormAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests<T>
            {
                [Before(LifecycleScope.Test)]
                public void Setup() { }
            }

            public class DerivedTests : BaseTests<int>
            {
                [Test]
                public void Run() { }
            }
            """);

        Assert.Contains("((global::TestProject.BaseTests<int>)instance).Setup()", registry);
    }

    [Fact]
    public async Task StaticBaseHook_IsCalledThroughItsDeclaringTypeAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                [Before(LifecycleScope.Class)]
                public static void SetupClass() { }
            }

            public class DerivedTests : BaseTests
            {
                [Test]
                public void Run() { }
            }
            """);

        Assert.Contains("global::TestProject.BaseTests.SetupClass()", registry);
    }

    [Fact]
    public async Task AssemblyScopedBaseHook_IsNotRepeatedPerDerivedClassAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                [Before(LifecycleScope.Assembly)]
                public static void StartOnce() { }
            }

            public class FirstTests : BaseTests
            {
                [Test]
                public void Run() { }
            }

            public class SecondTests : BaseTests
            {
                [Test]
                public void Run() { }
            }
            """);

        Assert.Equal(1, Occurrences(registry, ".StartOnce()"));
    }

    [Fact]
    public async Task BaseClassInAReferencedAssembly_ContributesItsHooksAsync()
    {
        var fixtureLibrary = await CompileLibraryAsync("Fixtures", """
            using NextUnit;

            namespace Fixtures;

            public class SharedFixture
            {
                [Before(LifecycleScope.Test)]
                public void SharedSetup() { }
            }
            """);

        var registry = await GenerateAsync("""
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

        Assert.Contains("((global::Fixtures.SharedFixture)instance).SharedSetup()", registry);
    }

    [Fact]
    public async Task InaccessibleBaseHook_ReportsNextUnit014AndIsNotEmittedAsync()
    {
        var (registry, diagnostics) = await GenerateWithDiagnosticsAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                [Before(LifecycleScope.Test)]
                protected void ProtectedSetup() { }
            }

            public class DerivedTests : BaseTests
            {
                [Test]
                public void Run() { }
            }
            """);

        Assert.True(diagnostics.Any(static diagnostic => diagnostic.Id == "NEXTUNIT015"), FormatIds(diagnostics));
        Assert.False(registry.Contains("ProtectedSetup", StringComparison.Ordinal), "ProtectedSetup" + " must not be emitted");
    }

    [Fact]
    public async Task InaccessibleHookOnTheTestClassItself_ReportsNextUnit014Async()
    {
        var (registry, diagnostics) = await GenerateWithDiagnosticsAsync("""
            using NextUnit;

            namespace TestProject;

            public class OwnTests
            {
                [Before(LifecycleScope.Test)]
                private void PrivateSetup() { }

                [Test]
                public void Run() { }
            }
            """);

        Assert.True(diagnostics.Any(static diagnostic => diagnostic.Id == "NEXTUNIT015"), FormatIds(diagnostics));
        Assert.False(registry.Contains("PrivateSetup", StringComparison.Ordinal), "PrivateSetup" + " must not be emitted");
    }

    [Fact]
    public async Task InternalBaseHookInAReferencedAssembly_ReportsNextUnit014Async()
    {
        var fixtureLibrary = await CompileLibraryAsync("Fixtures", """
            using NextUnit;

            namespace Fixtures;

            public class SharedFixture
            {
                [Before(LifecycleScope.Test)]
                internal void SharedSetup() { }
            }
            """);

        var (_, diagnostics) = await GenerateWithDiagnosticsAsync("""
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

        Assert.True(diagnostics.Any(static diagnostic => diagnostic.Id == "NEXTUNIT015"), FormatIds(diagnostics));
    }

    [Fact]
    public async Task InaccessibleBaseHookInAScopeTheRegistryDoesNotEmit_IsNotReportedAsync()
    {
        var (_, diagnostics) = await GenerateWithDiagnosticsAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                // Assembly scope is collected from static methods only, so this hook is emitted
                // nowhere and has never failed a build.
                [Before(LifecycleScope.Assembly)]
                private void IgnoredSetup() { }
            }

            public class DerivedTests : BaseTests
            {
                [Test]
                public void Run() { }
            }
            """);

        Assert.False(
            diagnostics.Any(static diagnostic => diagnostic.Id == "NEXTUNIT015"),
            FormatIds(diagnostics));
    }

    [Fact]
    public async Task InaccessibleOverrideSupersededByItsBaseDeclaration_IsNotReportedAsync()
    {
        var (registry, diagnostics) = await GenerateWithDiagnosticsAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                [Before(LifecycleScope.Test)]
                public virtual void Setup() { }
            }

            public class DerivedTests : BaseTests
            {
                [Before(LifecycleScope.Test)]
                protected override void Setup() { }

                [Test]
                public void Run() { }
            }
            """);

        Assert.False(
            diagnostics.Any(static diagnostic => diagnostic.Id == "NEXTUNIT015"),
            FormatIds(diagnostics));
        Assert.Contains("((global::TestProject.BaseTests)instance).Setup()", registry);
    }

    [Fact]
    public async Task BaseClassReachableOnlyThroughAnExternAlias_ReportsNextUnit014Async()
    {
        var fixtureLibrary = await CompileLibraryAsync("Fixtures", """
            using NextUnit;

            namespace Fixtures;

            public class SharedFixture
            {
                [Before(LifecycleScope.Test)]
                public void SharedSetup() { }
            }
            """,
            alias: "fixtures");

        var (registry, diagnostics) = await GenerateWithDiagnosticsAsync("""
            extern alias fixtures;
            using NextUnit;

            namespace TestProject;

            public class DerivedTests : fixtures::Fixtures.SharedFixture
            {
                [Test]
                public void Run() { }
            }
            """,
            fixtureLibrary);

        Assert.True(diagnostics.Any(static diagnostic => diagnostic.Id == "NEXTUNIT015"), FormatIds(diagnostics));
        Assert.False(registry.Contains("SharedSetup", StringComparison.Ordinal), "the unnameable hook must not be emitted");
    }

    [Fact]
    public async Task ExplicitInterfaceHookOnABaseClass_ReportsNextUnit017Async()
    {
        var (registry, diagnostics) = await GenerateWithDiagnosticsAsync("""
            using NextUnit;

            namespace TestProject;

            public interface IFixture
            {
                void Setup();
            }

            public class BaseTests : IFixture
            {
                [Before(LifecycleScope.Test)]
                void IFixture.Setup() { }
            }

            public class DerivedTests : BaseTests
            {
                [Test]
                public void Run() { }
            }
            """);

        Assert.True(diagnostics.Any(static diagnostic => diagnostic.Id == "NEXTUNIT017"), FormatIds(diagnostics));
        Assert.False(diagnostics.Any(static diagnostic => diagnostic.Id == "NEXTUNIT015"), FormatIds(diagnostics));
        Assert.False(registry.Contains(".Setup()", StringComparison.Ordinal), "the uncallable hook must not be emitted");
    }

    [Fact]
    public async Task ExplicitInterfaceHookInAnAssemblyWithNoTests_IsStillReportedAsync()
    {
        var (_, diagnostics) = await GenerateWithDiagnosticsAsync("""
            using NextUnit;

            namespace Fixtures;

            public interface IFixture
            {
                void Setup();
            }

            public class SharedFixture : IFixture
            {
                [Before(LifecycleScope.Test)]
                void IFixture.Setup() { }
            }
            """);

        // Imported metadata leaves this member out, so a consumer could never report it.
        Assert.True(diagnostics.Any(static diagnostic => diagnostic.Id == "NEXTUNIT017"), FormatIds(diagnostics));
    }

    [Fact]
    public async Task ExplicitInterfaceHookInAScopeTheRegistryDoesNotEmit_IsNotReportedAsync()
    {
        var (_, diagnostics) = await GenerateWithDiagnosticsAsync("""
            using NextUnit;

            namespace Fixtures;

            public interface IFixture
            {
                void Setup();
            }

            public class SharedFixture : IFixture
            {
                // Assembly scope is collected from static methods only, so this hook is emitted
                // nowhere whatever its declaration form.
                [Before(LifecycleScope.Assembly)]
                void IFixture.Setup() { }
            }
            """);

        Assert.False(diagnostics.Any(static diagnostic => diagnostic.Id == "NEXTUNIT017"), FormatIds(diagnostics));
    }

    [Fact]
    public async Task ExplicitInterfaceHookOverloads_AreEachReportedAsync()
    {
        var (_, diagnostics) = await GenerateWithDiagnosticsAsync("""
            using System.Threading;
            using NextUnit;

            namespace Fixtures;

            public interface IFixture
            {
                void Setup();
                void Setup(CancellationToken token);
                void Setup(int value);
                void Setup(in int value);
            }

            public class SharedFixture : IFixture
            {
                [Before(LifecycleScope.Test)]
                void IFixture.Setup() { }

                [Before(LifecycleScope.Test)]
                void IFixture.Setup(CancellationToken token) { }

                [Before(LifecycleScope.Test)]
                void IFixture.Setup(int value) { }

                [Before(LifecycleScope.Test)]
                void IFixture.Setup(in int value) { }
            }
            """);

        // Roslyn answers IFixture.Setup for all four, so a name-based report would silence three.
        Assert.Equal(4, diagnostics.Count(static diagnostic => diagnostic.Id == "NEXTUNIT017"));
    }

    [Fact]
    public async Task ExplicitInterfaceHooksOfTwoInterfaces_AreEachReportedAsync()
    {
        var (_, diagnostics) = await GenerateWithDiagnosticsAsync("""
            using NextUnit;

            namespace Fixtures;

            public interface IFirst
            {
                void Setup();
            }

            public interface ISecond
            {
                void Setup();
            }

            public class SharedFixture : IFirst, ISecond
            {
                [Before(LifecycleScope.Test)]
                void IFirst.Setup() { }

                [Before(LifecycleScope.Test)]
                void ISecond.Setup() { }
            }
            """);

        Assert.Equal(2, diagnostics.Count(static diagnostic => diagnostic.Id == "NEXTUNIT017"));
    }

    [Fact]
    public async Task ExplicitInterfaceHookCarryingBothDirections_IsReportedOnceAsync()
    {
        var (_, diagnostics) = await GenerateWithDiagnosticsAsync("""
            using NextUnit;

            namespace Fixtures;

            public interface IFixture
            {
                void Setup();
            }

            public class SharedFixture : IFixture
            {
                [Before(LifecycleScope.Test)]
                [After(LifecycleScope.Test)]
                void IFixture.Setup() { }
            }
            """);

        Assert.Equal(1, diagnostics.Count(static diagnostic => diagnostic.Id == "NEXTUNIT017"));
    }

    [Fact]
    public async Task StaticExplicitInterfaceHookInAGlobalScope_IsReportedAsync()
    {
        var (_, diagnostics) = await GenerateWithDiagnosticsAsync("""
            using NextUnit;

            namespace Fixtures;

            public interface IFixture
            {
                static abstract void Setup();
            }

            public class SharedFixture : IFixture
            {
                [Before(LifecycleScope.Assembly)]
                static void IFixture.Setup() { }
            }
            """);

        Assert.True(diagnostics.Any(static diagnostic => diagnostic.Id == "NEXTUNIT017"), FormatIds(diagnostics));
    }

    [Fact]
    public async Task InheritedHooks_CompileAsync()
    {
        var (compilation, _) = await RunAsync("""
            using System.Threading.Tasks;
            using NextUnit;

            namespace TestProject;

            public class BaseTests<T>
            {
                [Before(LifecycleScope.Test)]
                public Task BaseBefore() => Task.CompletedTask;

                [After(LifecycleScope.Class)]
                public static void BaseAfterClass() { }
            }

            public class DerivedTests : BaseTests<string>
            {
                [Test]
                public void Run() { }
            }
            """);

        Assert.Empty(compilation
            .GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(static diagnostic => diagnostic.ToString())
            .ToList());
    }

    [Fact]
    public async Task HooksOfSeveralClasses_EmitOneLevelPerClassAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                [Before(LifecycleScope.Test)]
                public void BaseBefore() { }

                [After(LifecycleScope.Test)]
                public void BaseAfter() { }
            }

            public class MidTests : BaseTests
            {
                [Before(LifecycleScope.Test)]
                public void MidFirst() { }

                [Before(LifecycleScope.Test)]
                public void MidSecond() { }
            }

            public class DerivedTests : MidTests
            {
                [Before(LifecycleScope.Test)]
                public void DerivedBefore() { }

                [After(LifecycleScope.Test)]
                public void DerivedAfter() { }

                [Test]
                public void Run() { }
            }
            """);

        Assert.Equal(["1/1", "2/0", "1/1"], EmittedLevels(registry, "TestLevels"));
    }

    [Fact]
    public async Task HooksOfOneClass_EmitNoLevelsAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public class PlainTests
            {
                [Before(LifecycleScope.Test)]
                public void Setup() { }

                [After(LifecycleScope.Test)]
                public void Cleanup() { }

                [Test]
                public void Run() { }
            }
            """);

        Assert.False(registry.Contains("LifecycleLevel", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ClassContributingOnlyAnotherScopesHooks_IsNotALevelOfThisScopeAsync()
    {
        var registry = await GenerateAsync("""
            using NextUnit;

            namespace TestProject;

            public class BaseTests
            {
                [Before(LifecycleScope.Class)]
                public void BaseSetupClass() { }
            }

            public class MidTests : BaseTests
            {
                [Before(LifecycleScope.Test)]
                public void MidBefore() { }

                [After(LifecycleScope.Test)]
                public void MidAfter() { }
            }

            public class DerivedTests : MidTests
            {
                [Before(LifecycleScope.Test)]
                public void DerivedBefore() { }

                [After(LifecycleScope.Test)]
                public void DerivedAfter() { }

                [Test]
                public void Run() { }
            }
            """);

        Assert.Equal(["1/1", "1/1"], EmittedLevels(registry, "TestLevels"));

        Assert.Empty(EmittedLevels(registry, "ClassLevels"));
    }

    private static IReadOnlyList<string> EmittedLevels(string registry, string propertyName)
    {
        var marker = propertyName + " = ";
        var start = registry.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0)
        {
            return [];
        }

        // Cut at the next lifecycle property, so a pair of the other scope cannot be picked up.
        var rest = registry.Substring(start + marker.Length);
        var end = rest.IndexOf("Methods = ", StringComparison.Ordinal);
        var nextLevels = rest.IndexOf("Levels = ", StringComparison.Ordinal);
        if (nextLevels >= 0 && (end < 0 || nextLevels < end))
        {
            end = nextLevels;
        }

        var block = end < 0 ? rest : rest.Substring(0, end);

        return Regex.Matches(block, @"BeforeCount = (-?\d+), AfterCount = (-?\d+)")
            .Select(static match => $"{match.Groups[1].Value}/{match.Groups[2].Value}")
            .ToList();
    }

    private static void AssertOrder(string registry, string propertyName, params string[] methodNames)
    {
        var block = ArrayBlock(registry, propertyName);
        var position = -1;

        foreach (var methodName in methodNames)
        {
            var next = block.IndexOf("." + methodName + "(", position + 1, StringComparison.Ordinal);
            Assert.True(next > position, $"'{methodName}' is missing or out of order in {propertyName}: {block}");
            position = next;
        }
    }

    private static string ArrayBlock(string registry, string propertyName)
    {
        var start = registry.IndexOf(propertyName + " = ", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{propertyName} is not emitted");

        var end = registry.IndexOf("Methods = ", start + propertyName.Length + 4, StringComparison.Ordinal);
        return end < 0 ? registry.Substring(start) : registry.Substring(start, end - start);
    }

    private static string FormatIds(IReadOnlyList<Diagnostic> diagnostics) =>
        $"reported: {string.Join(", ", diagnostics.Select(static diagnostic => diagnostic.Id))}";

    private static int Occurrences(string registry, string value) =>
        registry.Split([value], StringSplitOptions.None).Length - 1;

    private static async Task<string> GenerateAsync(string source, params MetadataReference[] references) =>
        (await GenerateWithDiagnosticsAsync(source, references)).Registry;

    private static async Task<(string Registry, IReadOnlyList<Diagnostic> Diagnostics)> GenerateWithDiagnosticsAsync(
        string source,
        params MetadataReference[] references)
    {
        var (_, result) = await RunAsync(source, references);

        var registry = result.Results.Single().GeneratedSources
            .Single(static generated => generated.HintName == "GeneratedTestRegistry.g.cs")
            .SourceText
            .ToString();

        return (registry, result.Diagnostics);
    }

    private static async Task<(Compilation Output, GeneratorDriverRunResult Result)> RunAsync(
        string source,
        params MetadataReference[] references)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source,
            OutputKind.DynamicallyLinkedLibrary,
            cancellationToken,
            extraReferences: references);

        var driver = GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _, cancellationToken);

        return (output, driver.GetRunResult());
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
