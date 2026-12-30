using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace NextUnit.Generator.Tests;

public sealed class MethodMetadataTests
{
    private const string Source = """
        using NextUnit;
        namespace Example;
        public class Tests
        {
            [Test, Arguments(2), Arguments(3)]
            public void Number(int value) { }
        }
        public static class Reader
        {
            public static string[] ReadRows(System.Threading.CancellationToken token)
            {
                var tests = NextUnit.Generated.GeneratedTestRegistry.TestCases;
                var method = tests[0].MethodMetadata!;
                return
                [
                    $"{method.ReturnTypeFullName}({string.Join(",", method.ParameterTypeFullNames)}) {method.FilePath}:{method.LineNumber}",
                    ReferenceEquals(method, tests[1].MethodMetadata).ToString(),
                ];
            }
        }
        """;

    [Theory]
    [InlineData("/sentinel/project/", "/sentinel/project/Numbers.cs", "Numbers.cs")]
    [InlineData(@"C:\sentinel\Project", @"c:\sentinel\Project\Area\Numbers.cs", "Area/Numbers.cs")]
    [InlineData("/sentinel/project", "/sentinel/project-extra/Numbers.cs", null)]
    [InlineData("/sentinel/project", "/sentinel/project/../Other/Numbers.cs", null)]
    [InlineData("/sentinel/project", "/sentinel/Project/Numbers.cs", null)]
    [InlineData("/sentinel/project", "/sentinel/project/C:/Other/Numbers.cs", null)]
    public async Task OnlyProjectRelativeLocationsReachTheAssemblyAsync(string root, string path, string? relative)
    {
        var token = TestContext.Current.CancellationToken;
        var compilation = await CreateCompilationAsync(path, token);
        var driver = Driver(root).RunGeneratorsAndUpdateCompilation(compilation, out var updated, out _, token);
        var metadata = GetFile(driver, "GeneratedTestMetadata.g.cs");
        var registry = GetFile(driver, "GeneratedTestRegistry.g.cs");
        Xunit.Assert.DoesNotContain("sentinel", metadata);
        Xunit.Assert.DoesNotContain("sentinel", registry);
        Assert.DoesNotContain(updated.GetDiagnostics(token), d => d.Severity == DiagnosticSeverity.Error);
        const string expected = "System.Void(System.Int32)";
        Assert.Equal(
            new[] { $"{expected} {relative}:{(relative is null ? 0 : 6)}", "True" },
            GeneratorDriverHarness.ReadRows(updated, "Example.Reader", token));
    }

    [Fact]
    public async Task SignatureUsesMetadataNamesIndependentOfRuntimeAssemblyVersionsAsync()
    {
        var token = TestContext.Current.CancellationToken;
        const string source = """
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using NextUnit;

            namespace Project.@namespace;
            public class Outer<T> { public class Inner<U> { } }
            public class GenericTests
            {
                public class Nested { }

                [Test]
                public Task<int> Types(int? x, List<string> words, Dictionary<string, List<int[]>[]> items,
                    bool[,] array, Nested nested, Dictionary<string, int>.KeyCollection keys,
                    Outer<string>.Inner<bool> pair, in long value)
                    => Task.FromResult(0);
            }
            """;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source, OutputKind.DynamicallyLinkedLibrary, token);
        var driver = Driver("/project").RunGenerators(compilation, token);
        var metadata = GetFile(driver, "GeneratedTestMetadata.g.cs");
        Assert.Contains("System.Threading.Tasks.Task`1<System.Int32>", metadata);
        Assert.Contains("System.Nullable`1<System.Int32>", metadata);
        Assert.Contains("System.Collections.Generic.List`1<System.String>", metadata);
        Assert.Contains("System.Collections.Generic.Dictionary`2<System.String,System.Collections.Generic.List`1<System.Int32[]>[]>", metadata);
        Assert.Contains("System.Boolean[,]", metadata);
        Assert.Contains("Project.namespace.GenericTests+Nested", metadata);
        Assert.Contains("System.Collections.Generic.Dictionary`2+KeyCollection<System.String,System.Int32>", metadata);
        Assert.Contains("Project.namespace.Outer`1+Inner`1<System.String,System.Boolean>", metadata);
        Assert.Contains("System.Int64&", metadata);
        Xunit.Assert.DoesNotContain("typeof(", metadata);
    }

    [Fact]
    public async Task MovingADeclarationUpdatesOnlyItsLocationAsync()
    {
        var token = TestContext.Current.CancellationToken;
        const string path = "/project/Numbers.cs";
        var compilation = await CreateCompilationAsync(path, token);
        var driver = Driver("/project").RunGenerators(compilation, token);
        var registry = GetFile(driver, "GeneratedTestRegistry.g.cs");
        var edited = compilation.ReplaceSyntaxTree(compilation.SyntaxTrees.Single(),
            CSharpSyntaxTree.ParseText("\n" + Source, path: path, cancellationToken: token));
        driver = driver.RunGenerators(edited, token);
        Assert.Equal(registry, GetFile(driver, "GeneratedTestRegistry.g.cs"));
        driver.RunGeneratorsAndUpdateCompilation(edited, out var updated, out _, token);
        Assert.Contains("Numbers.cs:7", GeneratorDriverHarness.ReadRows(updated, "Example.Reader", token)[0]);
        var outputs = driver.GetRunResult().Results.Single().TrackedOutputSteps.Values
            .SelectMany(steps => steps).SelectMany(step => step.Outputs);
        Assert.Single(outputs, output => output.Reason == IncrementalStepRunReason.Modified);
    }

    private static async Task<CSharpCompilation> CreateCompilationAsync(string path, CancellationToken token)
    {
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            Source, OutputKind.DynamicallyLinkedLibrary, token);
        return compilation.ReplaceSyntaxTree(compilation.SyntaxTrees.Single(),
            CSharpSyntaxTree.ParseText(Source, path: path, cancellationToken: token));
    }

    private static GeneratorDriver Driver(string root) =>
        GeneratorDriverHarness.CreateDriver(true, new GeneratorDriverHarness.GlobalOptionsProvider(
            new Dictionary<string, string> { ["build_property.ProjectDir"] = root }));

    private static string GetFile(GeneratorDriver driver, string hint) =>
        driver.GetRunResult().Results.Single().GeneratedSources.Single(file => file.HintName == hint).SourceText.ToString();
}
