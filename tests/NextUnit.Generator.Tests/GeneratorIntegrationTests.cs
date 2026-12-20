using System.Runtime.Loader;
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

        using var stream = new MemoryStream();
        var result = generated.Emit(stream, cancellationToken: cancellationToken);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        stream.Position = 0;

        // The generated module initializer installs a registry in Core. Keep it private to this test.
        var context = new AssemblyLoadContext(null, isCollectible: true);
        try
        {
            context.LoadFromAssemblyPath(typeof(TestAttribute).Assembly.Location);
            var assembly = context.LoadFromStream(stream);
            var readRows = assembly.GetType("TestProject.TestClass", throwOnError: true)!
                .GetMethod("ReadRows")!.CreateDelegate<Func<CancellationToken, string[]>>();
            Xunit.Assert.Equal(
                new[]
                {
                    "TestProject.TestClass.MultiSourceTest:TestProject.TestClass.Source1[0]=1",
                    "TestProject.TestClass.MultiSourceTest:TestProject.TestClass.Source2[0]=2"
                },
                readRows(cancellationToken).Order(StringComparer.Ordinal));
        }
        finally
        {
            context.Unload();
        }
    }
}
