using Microsoft.VisualStudio.TestPlatform.ObjectModel.Logging;
using NextUnit.Internal;

namespace NextUnit.TestAdapter;

// The adapter cannot reference the assembly under test, so the registry's names are a runtime contract.
internal static class RegistryDescriptorReader
{
    public static Type? TryResolveRegistryType(string source, IMessageLogger logger)
    {
        var loadResult = AssemblyLoader.TryLoadAssembly(source);
        if (!loadResult.Success)
        {
            AdapterDiagnostics.ReportAssemblyLoadFailure(logger, source, loadResult);
            return null;
        }

        return AssemblyLoader.GetTestRegistryType(loadResult.Assembly!);
    }

    public static IReadOnlyList<TDescriptor>? ReadDescriptors<TDescriptor>(
        Type registryType,
        string propertyName) =>
        AssemblyLoader.GetStaticPropertyValue<IReadOnlyList<TDescriptor>>(registryType, propertyName);

    public static Func<IEnumerable<TestDataDescriptor>, IEnumerable<TestCaseDescriptor>> CreateTestDataExpander(
        Type registryType,
        CancellationToken cancellationToken)
    {
        var registryCap = ReadRegistryCap(registryType);

        return descriptors => TestDataExpander.Expand(descriptors, cancellationToken, registryCap);
    }

    public static Func<IEnumerable<ClassDataSourceDescriptor>, IEnumerable<TestCaseDescriptor>> CreateClassDataSourceExpander(
        Type registryType, SharedInstanceStore store)
    {
        var registryCap = ReadRegistryCap(registryType);

        return descriptors => ClassDataSourceExpander.Expand(descriptors, registryCap, store);
    }

    // The cap and the descriptors must come from one registry, because VSTest can load several.
    public static Func<IEnumerable<CombinedDataSourceDescriptor>, IEnumerable<TestCaseDescriptor>> CreateCombinedExpander(
        Type registryType, SharedInstanceStore store)
    {
        var registryCap = ReadRegistryCap(registryType);

        return descriptors => CombinedDataSourceExpander.Expand(descriptors, registryCap, store);
    }

    private static int? ReadRegistryCap(Type registryType) =>
        AssemblyLoader.GetStaticStructPropertyValue<int>(registryType, MaxTestCasesPerMethodPropertyName);

    internal const string MaxTestCasesPerMethodPropertyName = "MaxTestCasesPerMethod";

    public static IEnumerable<TDescriptor> SelectDescriptorsToExpand<TDescriptor>(
        IReadOnlyList<TDescriptor> descriptors,
        HashSet<string>? selectedDescriptorIds,
        Func<TDescriptor, string> baseIdSelector,
        Func<TDescriptor, bool> isExplicitSelector) =>
        selectedDescriptorIds is not null
            ? descriptors.Where(descriptor => selectedDescriptorIds.Contains(baseIdSelector(descriptor)))
            : descriptors.Where(descriptor => !isExplicitSelector(descriptor));
}
