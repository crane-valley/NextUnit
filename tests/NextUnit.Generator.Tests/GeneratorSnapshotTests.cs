using Microsoft.CodeAnalysis;

namespace NextUnit.Generator.Tests;

public class GeneratorSnapshotTests
{
    [Fact]
    public Task PlainTest_MatchesSnapshotAsync() =>
        VerifySnapshotAsync("PlainTest", GeneratorSnapshotSources.PlainTest);

    [Fact]
    public Task ArgumentsTest_MatchesSnapshotAsync() =>
        VerifySnapshotAsync("ArgumentsTest", GeneratorSnapshotSources.ArgumentsTest);

    [Fact]
    public Task MatrixTest_MatchesSnapshotAsync() =>
        VerifySnapshotAsync("MatrixTest", GeneratorSnapshotSources.MatrixTest);

    [Fact]
    public Task TestDataTest_MatchesSnapshotAsync() =>
        VerifySnapshotAsync("TestDataTest", GeneratorSnapshotSources.TestDataTest);

    [Fact]
    public Task AsyncTestDataTest_MatchesSnapshotAsync() =>
        VerifySnapshotAsync("AsyncTestDataTest", GeneratorSnapshotSources.AsyncTestDataTest);

    [Fact]
    public Task DeferredTestDataTest_MatchesSnapshotAsync() =>
        VerifySnapshotAsync("DeferredTestDataTest", GeneratorSnapshotSources.DeferredTestDataTest);

    [Fact]
    public Task ClassDataSourceTest_MatchesSnapshotAsync() =>
        VerifySnapshotAsync("ClassDataSourceTest", GeneratorSnapshotSources.ClassDataSourceTest);

    [Fact]
    public Task MemberSourceRepeatTest_MatchesSnapshotAsync() =>
        VerifySnapshotAsync("MemberSourceRepeatTest", GeneratorSnapshotSources.MemberSourceRepeatTest);

    [Fact]
    public Task CombinedDataSourceTest_MatchesSnapshotAsync() =>
        VerifySnapshotAsync("CombinedDataSourceTest", GeneratorSnapshotSources.CombinedDataSourceTest);

    [Fact]
    public Task CombinedRepeatDataSourceTest_MatchesSnapshotAsync() =>
        VerifySnapshotAsync("CombinedRepeatDataSourceTest", GeneratorSnapshotSources.CombinedRepeatDataSourceTest);

    [Fact]
    public Task LifecycleScopesTest_MatchesSnapshotAsync() =>
        VerifySnapshotAsync("LifecycleScopesTest", GeneratorSnapshotSources.LifecycleScopesTest);

    [Fact]
    public Task DependencyMetadataTest_MatchesSnapshotAsync() =>
        VerifySnapshotAsync("DependencyMetadataTest", GeneratorSnapshotSources.DependencyMetadataTest);

    [Fact]
    public async Task DependencyMetadataTest_EmitsAlignedDependencyViewsAsync()
    {
        var registry = await GenerateRegistryAsync(GeneratorSnapshotSources.DependencyMetadataTest);
        var test = GeneratorDriverHarness.ReadPlan(registry).Single(static test => test.Dependencies.Count != 0);
        var dependencies = test.Dependencies.Select(static id => id.Value).ToArray();
        var dependencyInfoIds = test.DependencyInfos.Select(static info => info.DependsOnId.Value).ToArray();

        Assert.Equal(
            new[]
            {
                "TestProject.DependencyTests.First",
                "TestProject.DependencyTests.Second",
                "TestProject.DependencyTests.First",
                "TestProject.ExternalTests.External",
            },
            dependencies);
        Assert.Equal(dependencies, dependencyInfoIds);
    }

    [Fact]
    public Task ConstructorInjectionTest_MatchesSnapshotAsync() =>
        VerifySnapshotAsync("ConstructorInjectionTest", GeneratorSnapshotSources.ConstructorInjectionTest);

    [Fact]
    public Task UserEntryPointTest_MatchesSnapshotAsync() =>
        VerifySnapshotAsync("UserEntryPointTest", GeneratorSnapshotSources.UserEntryPointTest, emitsEntryPoint: false);

    private static async Task VerifySnapshotAsync(string caseName, string source, bool emitsEntryPoint = true)
    {
        var test = new CSharpSourceGeneratorVerifier<NextUnitGenerator>.Test
        {
            TestCode = source,
        };

        test.TestState.GeneratedSources.Add((
            typeof(NextUnitGenerator),
            "GeneratedTestRegistry.g.cs",
            ReadSnapshot($"{caseName}.GeneratedTestRegistry.g.cs.txt")));

        if (emitsEntryPoint)
        {
            test.TestState.GeneratedSources.Add((
                typeof(NextUnitGenerator),
                "Program.g.cs",
                ReadSnapshot("Program.g.cs.txt")));
        }

        test.SolutionTransforms.Add(static (solution, projectId) =>
        {
            var project = solution.GetProject(projectId)!;
            return solution.WithProjectCompilationOptions(
                projectId,
                project.CompilationOptions!.WithOutputKind(OutputKind.ConsoleApplication));
        });

        await test.RunAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<string> GenerateRegistryAsync(string source)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source,
            OutputKind.DynamicallyLinkedLibrary,
            cancellationToken);
        var driver = GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false)
            .RunGenerators(compilation, cancellationToken);

        return driver.GetRunResult().Results.Single().GeneratedSources
            .Single(static generated => generated.HintName == "GeneratedTestRegistry.g.cs")
            .SourceText
            .ToString();
    }

    private static string ReadSnapshot(string fileName) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Snapshots", fileName))
            .Replace("\r\n", "\n");
}
