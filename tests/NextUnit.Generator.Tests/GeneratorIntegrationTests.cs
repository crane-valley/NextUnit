using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace NextUnit.Generator.Tests;

public class GeneratorIntegrationTests
{
    [Fact]
    public async Task MultipleTestDataAttributes_RegisterAndExpandBothSourcesAsync()
    {
        const string source = """
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading;
            using NextUnit;
            using NextUnit.Internal;

            namespace TestProject;

            public class TestClass
            {
                public static IEnumerable<object[]> Source1 => new[] { new object[] { 1 } };
                public static IEnumerable<object[]> Source2 => new[] { new object[] { 2 } };

                [Test]
                [TestData(nameof(Source1))]
                [TestData(nameof(Source2))]
                public void MultiSourceTest(int a) { }

                public static string[] ReadRows(CancellationToken cancellationToken)
                {
                    var sources = GeneratedTestRegistryStore.Current!.TestDataDescriptors;
                    return TestDataExpander.Expand(sources, cancellationToken)
                        .Select(row => $"{row.Id.Value}={row.Arguments![0]}")
                        .ToArray();
                }
            }
            """;

        var cancellationToken = TestContext.Current.CancellationToken;
        // Use the test assembly's friend access to expand the registered descriptors.
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source, OutputKind.DynamicallyLinkedLibrary, cancellationToken, assemblyName: "NextUnit.Generator.Tests");
        GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false)
            .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics, cancellationToken);
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        var rows = GeneratorDriverHarness.ReadRows(generated, "TestProject.TestClass", cancellationToken);
        Xunit.Assert.Equal(
            new[]
            {
                "TestProject.TestClass.MultiSourceTest:TestProject.TestClass.Source1[0]=1",
                "TestProject.TestClass.MultiSourceTest:TestProject.TestClass.Source2[0]=2"
            },
            rows.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task StaticCases_PreserveIdentityDisplayNamesAndRepeatOrderAsync(bool compact, bool olderCore)
    {
        const string source = """
            using System.Linq;
            using System.Threading;
            using NextUnit;

            namespace TestProject;

            public class TestClass
            {
                [Test] public void Plain() { }
                [Test, Arguments()] public void Empty() { }
                [Test, Repeat(1)] public void Once() { }
                [Test, Arguments(3), Arguments(5), Repeat(2), DisplayName("item {0}")]
                public void Inline(int x) { }
                [Test, Repeat(2)] public void Grid([Matrix(7, 9)] int x) { }

                public static string[] ReadRows(CancellationToken token)
                {
                    var tests = NextUnit.Generated.GeneratedTestRegistry.TestCases;
                    if (ReferenceEquals(tests[1], tests[2]) || ReferenceEquals(tests[1].Arguments, tests[2].Arguments))
                    {
                        throw new System.InvalidOperationException("Repeats must have independent descriptors and argument arrays.");
                    }

                    return tests.Select(t => $"{t.Id.Value}|{t.DisplayName}|{t.RepeatIndex}|{(t.Arguments is { Length: 0 } ? "empty" : t.Arguments?[0])}")
                        .ToArray();
                }
            }
            """;

        var token = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source, OutputKind.DynamicallyLinkedLibrary, token, olderCore ? [GeneratorDriverHarness.HidePlanReader] : null);
        var options = new GeneratorDriverHarness.GlobalOptionsProvider(new Dictionary<string, string>
        {
            ["build_property.NextUnitCompactRepeats"] = compact.ToString(),
            ["build_property.NextUnitGenerateTestIndex"] = "true",
            ["build_property.ProjectDir"] = "/project",
        });
        GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false, options)
            .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics, token);
        Assert.Empty(diagnostics);
        var rows = GeneratorDriverHarness.ReadRows(generated, "TestProject.TestClass", token);
        Xunit.Assert.Equal(
            new[]
            {
                "TestProject.TestClass.Empty[0]|Empty()||empty",
                "TestProject.TestClass.Inline[0]#0|item 3 (Repeat #1)|0|3",
                "TestProject.TestClass.Inline[0]#1|item 3 (Repeat #2)|1|3",
                "TestProject.TestClass.Inline[1]#0|item 5 (Repeat #1)|0|5",
                "TestProject.TestClass.Inline[1]#1|item 5 (Repeat #2)|1|5",
                "TestProject.TestClass.Once#0|Once (Repeat #1)|0|",
                "TestProject.TestClass.Plain|Plain||",
                "TestProject.TestClass.Grid[M0]#0|Grid(x: 7) (Repeat #1)|0|7",
                "TestProject.TestClass.Grid[M0]#1|Grid(x: 7) (Repeat #2)|1|7",
                "TestProject.TestClass.Grid[M1]#0|Grid(x: 9) (Repeat #1)|0|9",
                "TestProject.TestClass.Grid[M1]#1|Grid(x: 9) (Repeat #2)|1|9"
            },
            rows);
    }

    [Fact]
    public async Task PlannedText_KeepsCharactersThatEndACellOrALineAsync()
    {
        const string source = """
            using System.Threading;
            using NextUnit;

            namespace TestProject;

            public class TestClass
            {
                private const string Text = "tab\tline\r\nslash\\0041 quotes\"\"\" separator\u2028 lone\ud800 pair\ud83d\ude00";

                [Test, DisplayName(Text), Category(Text)] public void Named() { }

                public static string[] ReadRows(CancellationToken token)
                {
                    var test = NextUnit.Generated.GeneratedTestRegistry.TestCases[0];
                    return [(test.DisplayName == Text).ToString(), (test.Categories[0] == Text).ToString()];
                }
            }
            """;

        var token = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(source, OutputKind.DynamicallyLinkedLibrary, token);
        GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false)
            .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out _, token);
        Assert.Equal(new[] { "True", "True" }, GeneratorDriverHarness.ReadRows(generated, "TestProject.TestClass", token));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task LargeRegistry_PreservesRowsAndSharesOnlyEquivalentFactoriesAsync(bool compact, bool olderCore)
    {
        var methods = string.Join("\n", Enumerable.Range(0, 127).Select(i =>
            $"[Test] public void P{i:D3}() => Last = nameof(P{i:D3});"));
        var source = $$"""
            using System;
            using System.Linq;
            using System.Threading;
            using NextUnit;
            using NextUnit.Core;

            namespace TestProject;

            public class Block
            {
                private string? Last;
                public Block(ITestContext context, ITestOutput output) { }
                {{methods}}
                [Test, KeyedData("row"), KeyedData("next"), Repeat(3)] public void Q(string key) { }
                [Test] public static void Static() { }
                [Test, Repeat(2)] public void Grid([Matrix(1, 2)] int x) { }

                public static string[] ReadRows(CancellationToken token)
                {
                    var cases = NextUnit.Generated.GeneratedTestRegistry.TestCases;
                    var factory = cases[0].TestClassFactory!;
                    var previous = factory(null!, null!);
                    foreach (var test in cases.Take(127))
                    {
                        if (!ReferenceEquals(factory, test.TestClassFactory))
                            throw new InvalidOperationException("Identical factories should share a delegate.");
                        var instance = (Block)test.TestClassFactory!(null!, null!);
                        if (ReferenceEquals(previous, instance) || instance.Last is not null)
                            throw new InvalidOperationException("A test instance was reused.");
                        test.TestMethod!(instance, token).GetAwaiter().GetResult();
                        if (instance.Last != test.MethodName)
                            throw new InvalidOperationException("Wrong method for " + test.Id.Value);
                        previous = instance;
                    }

                    if (cases.Single(t => t.MethodName == "Static").TestClassFactory!(null!, null!) is not null)
                        throw new InvalidOperationException("A static test created an unnecessary instance.");
                    var hooked = cases.Single(t => t.MethodName == "WithHook");
                    var testInstance = hooked.TestClassFactory!(null!, null!);
                    var classInstance = hooked.Lifecycle.ClassInstanceFactory!(null!, null!);
                    if (testInstance is not Hooked || classInstance is not Hooked || ReferenceEquals(testInstance, classInstance))
                        throw new InvalidOperationException("An instance hook lost its target.");
                    var classOnly = cases.Single(t => t.MethodName == "ClassOnly");
                    if (classOnly.TestClassFactory!(null!, null!) is not null ||
                        classOnly.Lifecycle.ClassInstanceFactory!(null!, null!) is not OnlyClassHook)
                        throw new InvalidOperationException("Class setup must not force a per-test instance.");
                    return cases.Select(t => t.Id.Value).ToArray();
                }
            }

            public class Hooked
            {
                [Before(LifecycleScope.Class)] public void Start() { }
                [Before(LifecycleScope.Test)] public void Setup() { }
                [Test] public static void WithHook() { }
            }

            public class OnlyClassHook
            {
                [Before(LifecycleScope.Class)] public void Start() { }
                [Test] public static void ClassOnly() { }
            }
            """;

        var token = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source, OutputKind.DynamicallyLinkedLibrary, token, olderCore ? [GeneratorDriverHarness.HidePlanReader] : null);
        var options = new GeneratorDriverHarness.GlobalOptionsProvider(new Dictionary<string, string>
        {
            ["build_property.NextUnitCompactRepeats"] = compact.ToString(),
            ["build_property.NextUnitGenerateTestIndex"] = "true",
        });
        var driver = GeneratorDriverHarness.CreateDriver(false, options)
            .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics, token);
        Assert.Empty(diagnostics);
        var registry = driver.GetRunResult().Results.Single().GeneratedSources
            .Single(item => item.HintName == "GeneratedTestRegistry.g.cs").SourceText.ToString();
        if (olderCore)
        {
            Xunit.Assert.Single(Regex.Matches(registry, @"new global::TestProject\.Block\("));
            Xunit.Assert.Single(Regex.Matches(registry, @"new global::TestProject\.Hooked\("));
            Xunit.Assert.Contains("private static void Fill1(", registry);
            Xunit.Assert.Contains(compact ? "cases[130 + repeat] = " : "cases[128] = ", registry);
        }

        var rows = GeneratorDriverHarness.ReadRows(generated, "TestProject.Block", token);
        var expected = Enumerable.Range(0, 127).Select(i => $"TestProject.Block.P{i:D3}").Concat(
        [
            "TestProject.Block.Q[key-row]#0", "TestProject.Block.Q[key-row]#1", "TestProject.Block.Q[key-row]#2",
            "TestProject.Block.Q[key-next]#0", "TestProject.Block.Q[key-next]#1", "TestProject.Block.Q[key-next]#2",
            "TestProject.Block.Static", "TestProject.Hooked.WithHook", "TestProject.OnlyClassHook.ClassOnly",
            "TestProject.Block.Grid[M0]#0", "TestProject.Block.Grid[M0]#1",
            "TestProject.Block.Grid[M1]#0", "TestProject.Block.Grid[M1]#1"
        ]);
        Xunit.Assert.Equal(expected, rows);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompactRepeats_BoundGeneratedSourceAndPreserveEscapedTextAsync(bool olderCore)
    {
        const string source = """
            using System.Threading;
            using NextUnit;
            namespace TestProject;
            public sealed class Many
            {
                [Test, Repeat(10000), DisplayName("say \"hi\" {x} \\ $")]
                public void Stress() { }
                public static string[] ReadRows(CancellationToken token)
                {
                    var tests = NextUnit.Generated.GeneratedTestRegistry.TestCases;
                    var last = tests[^1];
                    return [tests.Count.ToString(), last.Id.Value, last.DisplayName, last.RepeatIndex.ToString()!];
                }
            }
            """;
        var token = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source, OutputKind.DynamicallyLinkedLibrary, token, olderCore ? [GeneratorDriverHarness.HidePlanReader] : null);
        var options = new GeneratorDriverHarness.GlobalOptionsProvider(new Dictionary<string, string>
        {
            ["build_property.NextUnitCompactRepeats"] = olderCore.ToString(),
        });
        var driver = GeneratorDriverHarness.CreateDriver(false, options)
            .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics, token);
        Assert.Empty(diagnostics);
        var registry = driver.GetRunResult().Results.Single().GeneratedSources
            .Single(item => item.HintName == "GeneratedTestRegistry.g.cs");
        Assert.True(registry.SourceText.Length < 32_768);
        Xunit.Assert.DoesNotContain("TestIndexV1", registry.SourceText.ToString());

        var rows = GeneratorDriverHarness.ReadRows(generated, "TestProject.Many", token);
        Xunit.Assert.Equal(new[] { "10000", "TestProject.Many.Stress#9999", "say \"hi\" {x} \\ $ (Repeat #10000)", "9999" }, rows);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StaticArraySizeMatchesAdmittedRowsWhenInputsConflictAsync(bool compact)
    {
        // The standalone generator can see invalid counts without the NU0023 analyzer.
        const string source = """
            using System.Linq;
            using System.Threading;
            using NextUnit;
            namespace TestProject;
            public sealed class Mixed
            {
                [Test, Repeat(0)] public void Zero() { }
                [Test, Repeat(-1)] public void Negative() { }
                [Test, Repeat(2), MatrixExclusion(7)] public void Empty([Matrix(7)] int n) { }
                [Test, Repeat(2), Arguments(5)] public void Grid([Matrix(1, 2)] int n) { }

                public static string[] ReadRows(CancellationToken token) =>
                    NextUnit.Generated.GeneratedTestRegistry.TestCases.Select(t => t.Id.Value).ToArray();
            }
            """;
        var token = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(source, OutputKind.DynamicallyLinkedLibrary, token);
        var options = new GeneratorDriverHarness.GlobalOptionsProvider(new Dictionary<string, string>
        {
            ["build_property.NextUnitCompactRepeats"] = compact.ToString(),
        });
        GeneratorDriverHarness.CreateDriver(false, options)
            .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics, token);
        Assert.Equal("NEXTUNIT004", Assert.Single(diagnostics).Id);
        var rows = GeneratorDriverHarness.ReadRows(generated, "TestProject.Mixed", token);
        Xunit.Assert.Equal(new[]
        {
            "TestProject.Mixed.Negative", "TestProject.Mixed.Zero",
            "TestProject.Mixed.Grid[M0]#0", "TestProject.Mixed.Grid[M0]#1",
            "TestProject.Mixed.Grid[M1]#0", "TestProject.Mixed.Grid[M1]#1"
        }, rows);
    }
}
