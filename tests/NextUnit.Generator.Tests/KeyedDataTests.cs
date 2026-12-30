using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NextUnit.TestIndex;

namespace NextUnit.Generator.Tests;

public sealed class KeyedDataTests
{
    [Fact]
    public async Task ChangingTheAttributeAloneUpdatesBothRegistryAndIndexAsync()
    {
        const string source = """
            using System.Threading;
            using NextUnit;
            public class Checks
            {
                [Test, Arguments("same")]
                public void Read(string key) { }
                public static string[] ReadRows(CancellationToken token)
                    => [NextUnit.Generated.GeneratedTestRegistry.TestCases[0].Id.Value];
            }
            """;
        var token = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(source, OutputKind.DynamicallyLinkedLibrary, token);
        var options = new GeneratorDriverHarness.GlobalOptionsProvider(new Dictionary<string, string>
        {
            ["build_property.NextUnitGenerateTestIndex"] = "true",
        });
        var driver = GeneratorDriverHarness.CreateDriver(false, options);
        foreach (var (attribute, expected) in new[]
        {
            ("Arguments", "Checks.Read[0]"),
            ("KeyedData", "Checks.Read[key-same]"),
            ("Arguments", "Checks.Read[0]"),
        })
        {
            var previous = compilation.SyntaxTrees.Single();
            var edited = CSharpSyntaxTree.ParseText(source.Replace("Arguments", attribute, StringComparison.Ordinal),
                path: previous.FilePath, cancellationToken: token);
            compilation = compilation.ReplaceSyntaxTree(previous, edited);
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics, token);
            Assert.Empty(diagnostics);
            Assert.Equal(expected, Assert.Single(GeneratorDriverHarness.ReadRows(generated, "Checks", token)));

            using var assembly = new MemoryStream();
            Assert.True(generated.Emit(assembly, cancellationToken: token).Success);
            assembly.Position = 0;
            Assert.Equal(expected, Assert.Single(IndexExporter.Export(assembly, "hash").Entries).Key);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KeyedIdsSurviveReorderingAndSelectOnlyTheRequestedDataAsync(bool compact)
    {
        const string source = """
            using System;
            using System.Linq;
            using System.Threading;
            using System.Threading.Tasks;
            using NextUnit;
            public sealed class Checks
            {
                private string? _loaded;
                private CancellationToken _token;

                [Test, KeyedData("cold"), KeyedData("hot-us_2"), Repeat(2)]
                public ValueTask Lookup(string key, CancellationToken token)
                {
                    if (_loaded is not null || key != "hot-us_2" || token != _token)
                    {
                        throw new InvalidOperationException("Unexpected load");
                    }
                    _loaded = key;
                    return ValueTask.CompletedTask;
                }

                [Test, Arguments(7)]
                public void Lookup(int number) => throw new InvalidOperationException("Wrong overload");

                public static string[] ReadRows(CancellationToken token)
                {
                    var tests = NextUnit.Generated.GeneratedTestRegistry.TestCases;
                    var selected = tests.Single(t => t.Id.Value == "Checks.Lookup[key-hot-us_2]#1");
                    var instance = new Checks { _token = token };
                    selected.TestMethod!(instance, token).GetAwaiter().GetResult();
                    return tests.Select(t => t.Id.Value + "|" + t.Arguments![0]).Append(instance._loaded!).ToArray();
                }
            }
            """;
        var original = await CompileAsync(source, compact);
        var reordered = await CompileAsync(source.Replace(
            """KeyedData("cold"), KeyedData("hot-us_2")""",
            """KeyedData("hot-us_2"), KeyedData("cold")""", StringComparison.Ordinal), compact);
        var expected = new[]
        {
            "Checks.Lookup[key-cold]#0|cold",
            "Checks.Lookup[key-cold]#1|cold",
            "Checks.Lookup[key-hot-us_2]#0|hot-us_2",
            "Checks.Lookup[key-hot-us_2]#1|hot-us_2",
            "Checks.Lookup[0]|7",
            "hot-us_2"
        };
        Xunit.Assert.Equal(expected, original);
        Xunit.Assert.Equal(new[] { expected[2], expected[3], expected[0], expected[1], expected[4], expected[5] }, reordered);
    }

    [Theory]
    [InlineData("""[Test, KeyedData("")] public void Read(string key) {}""", "NEXTUNIT020")]
    [InlineData("""[Test, KeyedData(null!)] public void Read(string key) {}""", "NEXTUNIT020")]
    [InlineData("""[Test, KeyedData("private#1")] public void Read(string key) {}""", "NEXTUNIT020")]
    [InlineData("""[Test, KeyedData("same"), KeyedData("same")] public void Read(string key) {}""", "NEXTUNIT018")]
    [InlineData("""[Test, KeyedData("key")] public void Read() {}""", "NEXTUNIT021")]
    [InlineData("""[Test, KeyedData("key")] public void Read(int n) {}""", "NEXTUNIT021")]
    [InlineData("""[Test, KeyedData("key")] public void Read(ref string key) {}""", "NEXTUNIT021")]
    [InlineData("""[Test, KeyedData("key")] public void Read(string key, out CancellationToken token) => token = default;""", "NEXTUNIT021")]
    [InlineData("""[Test, KeyedData("key")] public void Read(string key, int n) {}""", "NEXTUNIT021")]
    [InlineData("""[Test, Arguments("arg"), KeyedData("key")] public void Read(string key) {}""", "NEXTUNIT021")]
    [InlineData("""[Test, KeyedData("key")] public void Read([Matrix("a")] string key) {}""", "NEXTUNIT021")]
    [InlineData("""[Test, KeyedData("key")] public void Read([Values("a")] string key) {}""", "NEXTUNIT021")]
    [InlineData("""[Test, KeyedData("key"), TestData(nameof(Rows))] public void Read(string key) {}""", "NEXTUNIT021")]
    [InlineData("""[Test, KeyedData("key"), ClassDataSource<List<string>>] public void Read(string key) {}""", "NEXTUNIT021")]
    [InlineData("""
        [Test, KeyedData("first"), KeyedData("overlap")] public void Read(string key) {}
        [Test, KeyedData("last"), KeyedData("overlap")] public void Read(string key, CancellationToken token) {}
        """, "NEXTUNIT018")]
    [InlineData("""[Test, Repeat(3), KeyedData("x"), KeyedData("y")] public void Read(string key) {}""", "NEXTUNIT013")]
    public async Task InvalidRowsReportOneActionableDiagnosticAsync(string members, string diagnostic)
    {
        var source = $$"""
            using NextUnit;
            using System.Collections.Generic;
            using System.Threading;
            public class Checks
            {
                public static IEnumerable<string> Rows() => ["value"];
                {{members}}
            }
            """;
        var token = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(source, OutputKind.DynamicallyLinkedLibrary, token);
        var options = new GeneratorDriverHarness.GlobalOptionsProvider(new Dictionary<string, string>
        {
            ["build_property.NextUnitMaxTestCasesPerMethod"] = "5",
            ["build_property.NextUnitCompactRepeats"] = "true",
        });
        GeneratorDriverHarness.CreateDriver(false, options)
            .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics, token);
        var error = Assert.Single(diagnostics);
        Assert.Equal(diagnostic, error.Id);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Xunit.Assert.DoesNotContain("private#1", error.GetMessage());
        Assert.DoesNotContain(generated.GetDiagnostics(token), d => d.Severity == DiagnosticSeverity.Error);
    }

    private static async Task<string[]> CompileAsync(string source, bool compact)
    {
        var token = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source, OutputKind.DynamicallyLinkedLibrary, token, compact ? [GeneratorDriverHarness.HidePlanReader] : null);
        var options = new GeneratorDriverHarness.GlobalOptionsProvider(new Dictionary<string, string>
        {
            ["build_property.NextUnitCompactRepeats"] = compact.ToString(),
            ["build_property.NextUnitGenerateTestIndex"] = "true",
        });
        GeneratorDriverHarness.CreateDriver(false, options)
            .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics, token);
        Assert.Empty(diagnostics);
        return GeneratorDriverHarness.ReadRows(generated, "Checks", token);
    }
}
