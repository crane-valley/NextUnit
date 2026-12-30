using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;

namespace NextUnit.Generator.Tests;

public class EntryPointGeneratorTests
{
    [Fact]
    public async Task NoExistingEntryPoint_GeneratesEntryPointAsync()
    {
        var source = @"
using NextUnit;

namespace TestProject;

public class TestClass
{
    [Test]
    public void SimpleTest()
    {
    }
}";

        var test = new CSharpSourceGeneratorVerifier<NextUnitGenerator>.Test
        {
            TestCode = source,
            TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck,
        };

        test.SolutionTransforms.Add((solution, projectId) =>
        {
            var project = solution.GetProject(projectId)!;
            var compilationOptions = project.CompilationOptions!;
            compilationOptions = compilationOptions.WithOutputKind(OutputKind.ConsoleApplication);
            return solution.WithProjectCompilationOptions(projectId, compilationOptions);
        });

        await test.RunAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ExistingEntryPoint_DoesNotGenerateEntryPointAsync()
    {
        var source = @"
using NextUnit;
using System.Threading.Tasks;

namespace TestProject;

public class TestClass
{
    [Test]
    public void SimpleTest()
    {
    }
}

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        return 0;
    }
}";

        var test = new CSharpSourceGeneratorVerifier<NextUnitGenerator>.Test
        {
            TestCode = source,
            TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck,
        };

        test.SolutionTransforms.Add((solution, projectId) =>
        {
            var project = solution.GetProject(projectId)!;
            var compilationOptions = project.CompilationOptions!;
            compilationOptions = compilationOptions.WithOutputKind(OutputKind.ConsoleApplication);
            return solution.WithProjectCompilationOptions(projectId, compilationOptions);
        });

        // A second entry point would fail with CS0017.
        await test.RunAsync(TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(OutputKind.ConsoleApplication)]
    [InlineData(OutputKind.DynamicallyLinkedLibrary)]
    public async Task CoreOnly_GeneratesRegistryWithoutPlatformCodeAsync(OutputKind outputKind)
    {
        var token = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            "public class Tests { [NextUnit.Test] public void Example() {} }", outputKind, token);
        var platform = compilation.GetTypeByMetadataName("NextUnit.Platform.NextUnitApplicationBuilderExtensions")!;
        compilation = compilation.RemoveReferences(compilation.GetMetadataReference(platform.ContainingAssembly)!);
        var result = GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false)
            .RunGenerators(compilation, token).GetRunResult();

        Assert.Equal("GeneratedTestRegistry.g.cs", Assert.Single(Assert.Single(result.Results).GeneratedSources).HintName);
        if (outputKind == OutputKind.ConsoleApplication)
        {
            Assert.Equal("NEXTUNIT019", Assert.Single(result.Diagnostics).Id);
        }
        else
        {
            Assert.Empty(result.Diagnostics);
        }
    }
}
