using NextUnit.Internal;
using NextUnit.Shared;
using Xunit;

namespace NextUnit.TestAdapter.Tests;

public sealed class RegistryDescriptorReaderCapTests
{
    [Fact]
    public void CreateCombinedExpander_BoundsEachRegistryByItsOwnCap()
    {
        var descriptor = CreateDescriptor(valuesPerParameter: 40);

        var generous = RegistryDescriptorReader.CreateCombinedExpander(typeof(GenerousRegistry), new SharedInstanceStore());
        var strict = RegistryDescriptorReader.CreateCombinedExpander(typeof(StrictRegistry), new SharedInstanceStore());

        Assert.Equal(40, generous([descriptor]).Count());
        Assert.Throws<InvalidOperationException>(() => strict([descriptor]).ToList());
    }

    [Fact]
    public void CreateCombinedExpander_RegistryWithoutTheProperty_UsesTheBuiltInDefault()
    {
        var descriptor = CreateDescriptor(valuesPerParameter: 40);
        var expander = RegistryDescriptorReader.CreateCombinedExpander(typeof(RegistryPredatingTheCap), new SharedInstanceStore());

        Assert.Equal(40, expander([descriptor]).Count());
        Assert.True(TestCaseExpansionPolicy.DefaultMaxTestCasesPerMethod > 40);
    }

    private static CombinedDataSourceDescriptor CreateDescriptor(int valuesPerParameter) => new()
    {
        BaseId = "Tests.AdapterCap.Combined",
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

    private sealed class CombinedTarget
    {
        public void Run(int only) => _ = only;
    }

    // The adapter finds these properties by name.
    private static class GenerousRegistry
    {
        public static int MaxTestCasesPerMethod { get; } = 40;
    }

    private static class StrictRegistry
    {
        public static int MaxTestCasesPerMethod { get; } = 39;
    }

    private static class RegistryPredatingTheCap
    {
    }
}
