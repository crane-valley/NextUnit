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

    [Fact]
    public async Task StaticCases_PreserveIdentityDisplayNamesAndRepeatOrderAsync()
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

                public static string[] ReadRows(CancellationToken token) =>
                    NextUnit.Generated.GeneratedTestRegistry.TestCases
                        .Select(t => $"{t.Id.Value}|{t.DisplayName}|{t.RepeatIndex}|{(t.Arguments is { Length: 0 } ? "empty" : t.Arguments?[0])}")
                        .ToArray();
            }
            """;

        var token = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(source, OutputKind.DynamicallyLinkedLibrary, token);
        GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false)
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
}
