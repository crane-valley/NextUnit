using Microsoft.CodeAnalysis;
using NextUnit.Internal;
using NextUnit.Shared;

namespace NextUnit.Generator.Tests;

public sealed class RegistryExpansionCapPropagationTests
{
    private const string PlainSource = """
        using NextUnit;

        namespace TestProject;

        public class CapTests
        {
            [Test]
            public void SimpleTest() { }
        }
        """;

    [Fact]
    public async Task Emit_WithoutTheProperty_CarriesTheDefaultAsync()
    {
        var registry = await GenerateRegistryAsync(configuredCap: null);

        Xunit.Assert.Contains(
            $"public static int MaxTestCasesPerMethod {{ get; }} = {TestCaseExpansionPolicy.DefaultMaxTestCasesPerMethod};",
            registry);
    }

    [Fact]
    public async Task Emit_WithTheProperty_CarriesTheConfiguredCapAsync()
    {
        var registry = await GenerateRegistryAsync(configuredCap: "50000");

        Xunit.Assert.Contains("public static int MaxTestCasesPerMethod { get; } = 50000;", registry);
    }

    [Fact]
    public async Task Emit_WiresTheCapThroughTheRegistryProviderAsync()
    {
        var registry = await GenerateRegistryAsync(configuredCap: "50000");

        Xunit.Assert.Contains(
            "public int MaxTestCasesPerMethod => GeneratedTestRegistry.MaxTestCasesPerMethod;",
            registry);
    }

    [Fact]
    public void Resolve_RegistryBaseline_IsHonoredWhenTheEnvironmentIsUnset()
    {
        Assert.Equal(50_000, TestCaseExpansionLimits.Resolve(rawValue: null, registryBaseline: 50_000));
    }

    [Fact]
    public void Resolve_NoRegistryBaseline_UsesTheBuiltInDefault()
    {
        Assert.Equal(
            TestCaseExpansionPolicy.DefaultMaxTestCasesPerMethod,
            TestCaseExpansionLimits.Resolve(rawValue: null, registryBaseline: null));
    }

    [Theory]
    [InlineData("70000", 70_000)]
    [InlineData("25", 25)]
    public void Resolve_EnvironmentOverride_BeatsTheRegistryBaseline(string rawValue, int expected)
    {
        Assert.Equal(expected, TestCaseExpansionLimits.Resolve(rawValue, registryBaseline: 50_000));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("100O")]
    public void Resolve_UnusableEnvironmentOverride_StillThrowsWithABaseline(string rawValue)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => TestCaseExpansionLimits.Resolve(rawValue, registryBaseline: 50_000));

        Xunit.Assert.Contains("50000", exception.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Resolve_NonPositiveRegistryBaseline_IsRefused(int registryBaseline)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => TestCaseExpansionLimits.Resolve(rawValue: null, registryBaseline));

        Xunit.Assert.Contains("not positive", exception.Message);
    }

    [Fact]
    public void Resolve_NonPositiveRegistryBaseline_IsRefusedEvenWithAUsableOverride()
    {
        Assert.Throws<InvalidOperationException>(
            () => TestCaseExpansionLimits.Resolve("50", registryBaseline: 0));
    }

    [Fact]
    public void RegistryWithoutTheMember_ReportsTheBuiltInDefault()
    {
        IGeneratedTestRegistry registry = new RegistryPredatingTheCap();

        Assert.Equal(TestCaseExpansionPolicy.DefaultMaxTestCasesPerMethod, registry.MaxTestCasesPerMethod);
    }

    [Fact]
    public void ExpandSingle_AppliesThePassedBaseline()
    {
        var descriptor = CreateDescriptor(valuesPerParameter: 40);

        Assert.Equal(40, CombinedDataSourceExpander.ExpandSingle(descriptor, registryMaxTestCasesPerMethod: 40).Count());
        Assert.Throws<InvalidOperationException>(
            () => CombinedDataSourceExpander.ExpandSingle(descriptor, registryMaxTestCasesPerMethod: 39).ToList());
    }

    private static CombinedDataSourceDescriptor CreateDescriptor(int valuesPerParameter) => new()
    {
        BaseId = "Tests.CapPropagation.Combined",
        TestClass = typeof(CombinedTarget),
        MethodName = nameof(CombinedTarget.Run),
        ParameterTypes = [typeof(int)],
        ParameterSources =
        [
            new ParameterDataSource
            {
                ParameterIndex = 0,
                ParameterName = "only",
                Kind = ParameterDataSourceKind.Inline,
                InlineValues = Enumerable.Range(0, valuesPerParameter).Cast<object?>().ToArray(),
            }
        ],
    };

    private static async Task<string> GenerateRegistryAsync(string? configuredCap)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            PlainSource,
            OutputKind.DynamicallyLinkedLibrary,
            cancellationToken);

        var optionsProvider = configuredCap is null
            ? null
            : new GeneratorDriverHarness.GlobalOptionsProvider(
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["build_property.NextUnitMaxTestCasesPerMethod"] = configuredCap
                });

        var driver = GeneratorDriverHarness
            .CreateDriver(trackIncrementalGeneratorSteps: false, optionsProvider)
            .RunGenerators(compilation, cancellationToken);

        return driver.GetRunResult().Results.Single().GeneratedSources
            .Single(static generated => generated.HintName == "GeneratedTestRegistry.g.cs")
            .SourceText
            .ToString();
    }

    private sealed class CombinedTarget
    {
        public void Run(int only) => _ = only;
    }

    private sealed class RegistryPredatingTheCap : IGeneratedTestRegistry
    {
        public IReadOnlyList<TestCaseDescriptor> TestCases => [];

        public IReadOnlyList<TestDataDescriptor> TestDataDescriptors => [];

        public IReadOnlyList<ClassDataSourceDescriptor> ClassDataSourceDescriptors => [];

        public IReadOnlyList<CombinedDataSourceDescriptor> CombinedDataSourceDescriptors => [];

        public LifecycleMethodDelegate[] GlobalBeforeAssemblyMethods => [];

        public LifecycleMethodDelegate[] GlobalAfterAssemblyMethods => [];

        public LifecycleMethodDelegate[] GlobalBeforeSessionMethods => [];

        public LifecycleMethodDelegate[] GlobalAfterSessionMethods => [];
    }
}
