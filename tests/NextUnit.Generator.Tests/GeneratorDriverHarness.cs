using System.Globalization;
using System.Runtime.Loader;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.Testing.Platform.Builder;
using NextUnit.Internal;

namespace NextUnit.Generator.Tests;

internal static class GeneratorDriverHarness
{
    public static async Task<CSharpCompilation> CreateCompilationAsync(
        string source,
        OutputKind outputKind,
        CancellationToken cancellationToken,
        IEnumerable<MetadataReference>? extraReferences = null,
        string assemblyName = "TestProject")
    {
        var references = await TestReferenceAssemblies.Net10.ResolveAsync(language: null, cancellationToken);

        return CSharpCompilation.Create(
            assemblyName,
            new[] { CSharpSyntaxTree.ParseText(source, path: "Test0.cs", cancellationToken: cancellationToken) },
            references.AddRange(new MetadataReference[]
            {
                MetadataReference.CreateFromFile(typeof(TestAttribute).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(TestApplication).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(Platform.NextUnitApplicationBuilderExtensions).Assembly.Location),
            }).AddRange(extraReferences ?? []),
            new CSharpCompilationOptions(outputKind, nullableContextOptions: NullableContextOptions.Enable));
    }

    // A type that two references define cannot be looked up, just like one that an older Core lacks.
    public static MetadataReference HidePlanReader { get; } = CSharpCompilation.Create(
        "Duplicate",
        [CSharpSyntaxTree.ParseText("namespace NextUnit.Internal { public class GeneratedTestPlan { } }")],
        [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).ToMetadataReference();

    public static string[] ReadRows(Compilation generated, string typeName, CancellationToken cancellationToken)
    {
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
            var readRows = assembly.GetType(typeName, throwOnError: true)!
                .GetMethod("ReadRows")!.CreateDelegate<Func<CancellationToken, string[]>>();
            return readRows(cancellationToken);
        }
        finally
        {
            context.Unload();
        }
    }

    public static TestCaseDescriptor[] ReadPlan(string registry)
    {
        var plan = PlanBytes(registry, "Plan");
        var count = int.Parse(
            Regex.Match(registry, @"ReadCases\(Plan, (\d+),").Groups[1].Value, CultureInfo.InvariantCulture);

        return GeneratedTestPlan.ReadCases(plan, count, static _ => new PlannedClass(), new TestMethodMetadata[256]);
    }

    public static GeneratedTestSources ReadSources(string registry) => GeneratedTestPlan.ReadSources(
        PlanBytes(registry, "SourcePlan"), static _ => new PlannedClass(),
        Enumerable.Repeat(Type.EmptyTypes, 256).ToArray(), new TestMethodMetadata[256]);

    private static byte[] PlanBytes(string registry, string name)
    {
        var start = $"ReadOnlySpan<byte> {name} =>\n";
        var text = registry[(registry.IndexOf(start, StringComparison.Ordinal) + start.Length)..];
        text = text[..text.IndexOf($"\n{text[..text.IndexOf('\n')]}u8;\n", StringComparison.Ordinal)];
        var lines = text.Split('\n').Select(static line => line.TrimStart(' ')).ToArray();
        return Encoding.UTF8.GetBytes(string.Join('\n', lines[1..]));
    }

    private sealed class PlannedClass() : GeneratedTestClass(typeof(object))
    {
        public override RetryPolicyFactoryDelegate GetRetryPolicyFactory(int method) =>
            static () => throw new NotSupportedException();

        public override Type GetDisplayNameFormatter(int method) => typeof(object);

        public override Type GetSourceType(int index) => typeof(string);
    }

    public static GeneratorDriver CreateDriver(
        bool trackIncrementalGeneratorSteps,
        AnalyzerConfigOptionsProvider? optionsProvider = null) =>
        CSharpGeneratorDriver.Create(
            new[] { new NextUnitGenerator().AsSourceGenerator() },
            additionalTexts: null,
            parseOptions: null,
            optionsProvider: optionsProvider,
            driverOptions: new GeneratorDriverOptions(
                IncrementalGeneratorOutputKind.None,
                trackIncrementalGeneratorSteps));

    internal sealed class GlobalOptionsProvider(IReadOnlyDictionary<string, string> properties)
        : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(properties);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;

        private sealed class Options(IReadOnlyDictionary<string, string> properties) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, out string value)
            {
                if (properties.TryGetValue(key, out var found))
                {
                    value = found;
                    return true;
                }

                value = string.Empty;
                return false;
            }
        }
    }
}
