using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace NextUnit.Generator.Tests;

/// <summary>
/// Regression test for incremental caching of the generator pipeline.
/// </summary>
public class GeneratorIncrementalCachingTests
{
    private const string OriginalSource = """
        using NextUnit;

        namespace TestProject;

        public class CachingTests
        {
            [Test]
            public void SimpleTest()
            {
            }
        }
        """;

    /// <summary>
    /// The same source plus a member that contributes nothing to the generated registry.
    /// Editing the file must not force the source output to be recomputed.
    /// </summary>
    private const string EditedSource = """
        using NextUnit;

        namespace TestProject;

        public class CachingTests
        {
            private readonly int _unrelated = 42;

            [Test]
            public void SimpleTest()
            {
            }
        }
        """;

    [Fact]
    public async Task TestAndTimeoutEdits_UpdateRegistryLikeCleanGenerationAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            OriginalSource, OutputKind.DynamicallyLinkedLibrary, cancellationToken);
        var driver = GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: true)
            .RunGenerators(compilation, cancellationToken);
        const string originalId = "TestProject.CachingTests.SimpleTest";
        const string updatedId = "TestProject.CachingTests.RenamedTest";
        Assert.Contains(originalId, Registry(driver));
        Xunit.Assert.DoesNotContain("TimeoutMs = ", Registry(driver));

        var timed = OriginalSource.Replace("[Test]", "[Test, Timeout(1234)]", StringComparison.Ordinal);
        var updated = Regenerate(timed);
        Assert.Contains(originalId, updated);
        Assert.Contains("TimeoutMs = 1234", updated);

        var renamed = Regenerate(timed.Replace("SimpleTest", "RenamedTest", StringComparison.Ordinal));
        Xunit.Assert.DoesNotContain(originalId, renamed);
        Assert.Contains(updatedId, renamed);
        Assert.Contains("TimeoutMs = 1234", renamed);

        var reset = Regenerate(OriginalSource);
        Assert.Contains(originalId, reset);
        Xunit.Assert.DoesNotContain("TimeoutMs = ", reset);

        string Regenerate(string source)
        {
            compilation = compilation.ReplaceSyntaxTree(
                compilation.SyntaxTrees.Single(),
                CSharpSyntaxTree.ParseText(source, path: "Test0.cs", cancellationToken: cancellationToken));
            driver = driver.RunGenerators(compilation, cancellationToken);
            var clean = GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false)
                .RunGenerators(compilation, cancellationToken);
            var registry = Registry(driver);
            Assert.Equal(Registry(clean), registry);
            return registry;
        }

        static string Registry(GeneratorDriver driver) => driver.GetRunResult().Results.Single().GeneratedSources
            .Single(generated => generated.HintName == "GeneratedTestRegistry.g.cs").SourceText.ToString();
    }

    [Fact]
    public async Task BodyEdit_ReusesOutputsButChangesInAnotherFileRefreshInheritedDefaultsAsync()
    {
        var token = TestContext.Current.CancellationToken;
        const string tests = """
            using Check = NextUnit.TestAttribute;
            namespace Project;
            public partial class Suite : Defaults
            {
                [Check, Other.Timeout(222)] public void First() => System.GC.KeepAlive(1);
                [Check] public void Second() { }
            }
            public class Standalone
            {
                [Check] public void Fourth() { }
            }
            """;
        const string defaults = """
            [assembly: NextUnit.Timeout(9999)]
            namespace Other
            {
                public class TimeoutAttribute : System.Attribute { public TimeoutAttribute(int value) { } }
            }
            namespace Project
            {
                [NextUnit.Timeout(1234)] public class Defaults { }
                public partial class Suite { [NextUnit.Test] public void Third() { } }
            }
            """;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            tests, OutputKind.DynamicallyLinkedLibrary, token);
        var first = compilation.SyntaxTrees.Single();
        var other = CSharpSyntaxTree.ParseText(defaults, (CSharpParseOptions)first.Options, path: "Defaults.cs", cancellationToken: token);
        compilation = compilation.AddSyntaxTrees(other);
        var options = new GeneratorDriverHarness.GlobalOptionsProvider(
            new Dictionary<string, string> { ["build_property.ProjectDir"] = "/project" });
        GeneratorDriver Create() => GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: true, options);
        var driver = Create().RunGenerators(compilation, token);
        var initial = Registry(driver);
        CheckTimeouts(initial, inherited: 1234, standalone: 9999);
        Xunit.Assert.DoesNotContain("TimeoutMs = 222", initial);

        compilation = compilation.ReplaceSyntaxTree(first, first.WithChangedText(
            SourceText.From(tests.Replace("Alive(1)", "Alive(2)", StringComparison.Ordinal))));
        driver = driver.RunGenerators(compilation, token);
        Assert.Equal(initial, Registry(driver));
        var outputs = driver.GetRunResult().Results.Single().TrackedOutputSteps.Values
            .SelectMany(steps => steps).SelectMany(step => step.Outputs).ToArray();
        Assert.NotEmpty(outputs);
        Assert.All(outputs, output => Assert.Equal(IncrementalStepRunReason.Cached, output.Reason));

        var changedAssembly = defaults.Replace("9999", "5678", StringComparison.Ordinal);
        CheckEdit(changedAssembly, inherited: 1234, standalone: 5678);
        CheckEdit(changedAssembly.Replace("[NextUnit.Timeout(1234)]", "", StringComparison.Ordinal),
            inherited: 5678, standalone: 5678);

        void CheckEdit(string source, int inherited, int standalone)
        {
            var updatedTree = other.WithChangedText(SourceText.From(source));
            compilation = compilation.ReplaceSyntaxTree(other, updatedTree);
            other = updatedTree;
            driver = driver.RunGenerators(compilation, token);
            var updated = Registry(driver);
            CheckTimeouts(updated, inherited, standalone);
            Assert.Equal(Registry(Create().RunGenerators(compilation, token)), updated);
        }

        static void CheckTimeouts(string registry, int inherited, int standalone)
        {
            var entries = registry.Split("Id = new global::NextUnit.Internal.TestCaseId(").Skip(1).ToArray();
            Assert.Equal(4, entries.Length);
            foreach (var name in new[] { "Suite.First", "Suite.Second", "Suite.Third", "Standalone.Fourth" })
            {
                var entry = entries.Single(text => text.StartsWith($"\"Project.{name}\"", StringComparison.Ordinal));
                var expected = name == "Standalone.Fourth" ? standalone : inherited;
                Assert.Contains($"TimeoutMs = {expected},", entry);
            }
        }

        static string Registry(GeneratorDriver current) => current.GetRunResult().Results.Single().GeneratedSources
            .Single(source => source.HintName == "GeneratedTestRegistry.g.cs").SourceText.ToString();
    }

    [Fact]
    public async Task UnrelatedEditInSameFile_KeepsSourceOutputCachedAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            OriginalSource,
            OutputKind.DynamicallyLinkedLibrary,
            cancellationToken);

        var driver = GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: true)
            .RunGenerators(compilation, cancellationToken);

        var editedCompilation = compilation.ReplaceSyntaxTree(
            compilation.SyntaxTrees.Single(),
            CSharpSyntaxTree.ParseText(EditedSource, path: "Test0.cs", cancellationToken: cancellationToken));

        driver = driver.RunGenerators(editedCompilation, cancellationToken);

        var outputReasons = driver.GetRunResult().Results.Single()
            .TrackedOutputSteps
            .SelectMany(step => step.Value)
            .SelectMany(step => step.Outputs)
            .Select(output => output.Reason)
            .ToList();

        Assert.NotEmpty(outputReasons);
        Assert.All(
            outputReasons,
            reason => Assert.True(
                reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
                $"Source output was recomputed with reason '{reason}' after an edit that cannot affect the generated registry."));
    }
}
