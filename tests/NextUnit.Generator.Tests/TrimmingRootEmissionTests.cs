using Microsoft.CodeAnalysis;

namespace NextUnit.Generator.Tests;

public class TrimmingRootEmissionTests
{
    [Fact]
    public async Task ClassDataSource_IsRootedAsync()
    {
        var registry = await GenerateRegistryAsync("""
            using NextUnit;
            using System.Collections;
            using System.Collections.Generic;

            namespace TestProject;

            public sealed class Rows : IEnumerable<object[]>
            {
                public IEnumerator<object[]> GetEnumerator() => throw new System.NotImplementedException();

                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            }

            public class DataTests
            {
                [Test]
                [ClassDataSource<Rows>]
                public void Consumes(int value)
                {
                }
            }
            """);

        Assert.Contains(RootFor("global::TestProject.Rows"), registry);
    }

    [Fact]
    public async Task TestDataMemberType_IsRootedAsync()
    {
        var registry = await GenerateRegistryAsync("""
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            public static class Fixtures
            {
                public static IEnumerable<object[]> Rows => new[] { new object[] { 1 } };
            }

            public class DataTests
            {
                [Test]
                [TestData("Rows", MemberType = typeof(Fixtures))]
                public void Consumes(int value)
                {
                }
            }
            """);

        Assert.Contains(RootFor("global::TestProject.Fixtures"), registry);
    }

    [Fact]
    public async Task CombinedParameterSourceTypes_AreRootedAsync()
    {
        var registry = await GenerateRegistryAsync("""
            using NextUnit;
            using System.Collections;
            using System.Collections.Generic;

            namespace TestProject;

            public static class Fixtures
            {
                public static IEnumerable<int> Numbers => new[] { 1 };
            }

            public sealed class Letters : IEnumerable<string>
            {
                public IEnumerator<string> GetEnumerator() => throw new System.NotImplementedException();

                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            }

            public class DataTests
            {
                [Test]
                public void Consumes(
                    [ValuesFromMember("Numbers", MemberType = typeof(Fixtures))] int number,
                    [ValuesFrom<Letters>] string letter)
                {
                }
            }
            """);

        Assert.Contains(RootFor("global::TestProject.Fixtures"), registry);
        Assert.Contains(RootFor("global::TestProject.Letters"), registry);
    }

    [Fact]
    public async Task ClassDataSourceShadowedByParameterSource_IsNotRootedAsync()
    {
        var registry = await GenerateRegistryAsync("""
            using NextUnit;
            using System.Collections;
            using System.Collections.Generic;

            namespace TestProject;

            public sealed class Rows : IEnumerable<object[]>
            {
                public IEnumerator<object[]> GetEnumerator() => throw new System.NotImplementedException();

                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            }

            public class DataTests
            {
                [Test]
                [ClassDataSource<Rows>]
                public void Consumes([Values(1, 2)] int value)
                {
                }
            }
            """);

        Xunit.Assert.DoesNotContain(RootFor("global::TestProject.Rows"), registry, StringComparison.Ordinal);
        Assert.Contains(RootFor("global::TestProject.DataTests"), registry);
    }

    [Fact]
    public async Task TestDataMemberTypeShadowedByParameterSource_IsNotRootedAsync()
    {
        var registry = await GenerateRegistryAsync("""
            using NextUnit;
            using System.Collections.Generic;

            namespace TestProject;

            public static class Fixtures
            {
                public static IEnumerable<object[]> Rows => new[] { new object[] { 1 } };
            }

            public class DataTests
            {
                [Test]
                [TestData("Rows", MemberType = typeof(Fixtures))]
                public void Consumes([Values(1, 2)] int value)
                {
                }
            }
            """);

        Xunit.Assert.DoesNotContain(RootFor("global::TestProject.Fixtures"), registry, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShadowedPrivateNestedClassDataSource_CompilesAsync()
    {
        await AssertGeneratedOutputCompilesAsync("""
            using NextUnit;
            using System.Collections;
            using System.Collections.Generic;

            namespace TestProject;

            public class DataTests
            {
                private sealed class Rows : IEnumerable<object[]>
                {
                    public IEnumerator<object[]> GetEnumerator() => throw new System.NotImplementedException();

                    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
                }

                [Test]
                [ClassDataSource<Rows>]
                public void Consumes([Values(1, 2)] int value)
                {
                }
            }
            """);
    }

    private static string RootFor(string typeName) =>
        $"DynamicallyAccessedMemberTypes.All, typeof({typeName}))]";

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

    private static async Task AssertGeneratedOutputCompilesAsync(string source)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source,
            OutputKind.DynamicallyLinkedLibrary,
            cancellationToken);

        GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false)
            .RunGeneratorsAndUpdateCompilation(compilation, out var updated, out _, cancellationToken);

        var errors = updated.GetDiagnostics(cancellationToken)
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(static diagnostic => diagnostic.ToString())
            .ToArray();

        Assert.Empty(errors);
    }
}
