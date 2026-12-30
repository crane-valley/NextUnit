using Microsoft.VisualStudio.TestPlatform.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Adapter;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Logging;
using NextUnit.Internal;

namespace NextUnit.TestAdapter;

/// <summary>
/// VSTest adapter for discovering NextUnit tests.
/// </summary>
/// <remarks>
/// Expanding a class or combined data source instantiates it, so discovery populates the shared
/// instance store and owns what it put there: <see cref="SharedInstanceCleanup"/> empties the store
/// once every source has been reported. Nothing else would, because a discovery is not always
/// followed by a run in the same process.
/// </remarks>
[DefaultExecutorUri(NextUnitTestExecutor.ExecutorUri)]
[FileExtension(".dll")]
[FileExtension(".exe")]
public sealed class NextUnitTestDiscoverer : ITestDiscoverer
{

    /// <summary>
    /// Discovers tests from the specified sources.
    /// </summary>
    public void DiscoverTests(
        IEnumerable<string> sources,
        IDiscoveryContext discoveryContext,
        IMessageLogger logger,
        ITestCaseDiscoverySink discoverySink)
    {
        var store = new SharedInstanceStore();
        logger.SendMessage(TestMessageLevel.Informational, "NextUnit: Starting test discovery");

        try
        {
            foreach (var source in sources)
            {
                try
                {
                    DiscoverTestsInAssembly(source, logger, discoverySink, store);
                }
                catch (Exception ex)
                {
                    if (ExceptionHelper.IsCriticalFailure(ex))
                    {
                        throw;
                    }

                    AdapterDiagnostics.ReportSourceFailure(logger, "discovering tests", source, ex);
                }
            }
        }
        finally
        {
            SharedInstanceCleanup.Run(logger, store);
        }
    }

    private static void DiscoverTestsInAssembly(
        string source,
        IMessageLogger logger,
        ITestCaseDiscoverySink discoverySink,
        SharedInstanceStore store)
    {
        var registryType = RegistryDescriptorReader.TryResolveRegistryType(source, logger);
        if (registryType is null)
        {
            return;
        }

        logger.SendMessage(TestMessageLevel.Informational, DiagnosticPolicy.Shared
            ? "NextUnit: Found test registry."
            : $"NextUnit: Found test registry in {Path.GetFileName(source)}");

        var testCases = RegistryDescriptorReader.ReadDescriptors<TestCaseDescriptor>(registryType, "TestCases");
        if (testCases is null)
        {
            logger.SendMessage(TestMessageLevel.Warning, "NextUnit: TestCases property not found or returned null");
            return;
        }

        logger.SendMessage(TestMessageLevel.Informational, $"NextUnit: Found {testCases.Count} static test cases");
        SendTestCases(testCases, source, discoverySink);

        // ITestDiscoverer has no cancellation contract, so there is no token to pass.
        DiscoverExpandedTests<TestDataDescriptor>(
            registryType,
            "TestDataDescriptors",
            "test data",
            RegistryDescriptorReader.CreateTestDataExpander(registryType, CancellationToken.None),
            source,
            logger,
            discoverySink);

        DiscoverExpandedTests<ClassDataSourceDescriptor>(
            registryType,
            "ClassDataSourceDescriptors",
            "class data source",
            RegistryDescriptorReader.CreateClassDataSourceExpander(registryType, store),
            source,
            logger,
            discoverySink);

        DiscoverExpandedTests<CombinedDataSourceDescriptor>(
            registryType,
            "CombinedDataSourceDescriptors",
            "combined data source",
            RegistryDescriptorReader.CreateCombinedExpander(registryType, store),
            source,
            logger,
            discoverySink);
    }

    private static void DiscoverExpandedTests<TDescriptor>(
        Type registryType,
        string propertyName,
        string descriptorLabel,
        Func<IEnumerable<TDescriptor>, IEnumerable<TestCaseDescriptor>> expand,
        string source,
        IMessageLogger logger,
        ITestCaseDiscoverySink discoverySink)
    {
        var descriptors = RegistryDescriptorReader.ReadDescriptors<TDescriptor>(registryType, propertyName);
        if (descriptors is null || descriptors.Count == 0)
        {
            return;
        }

        logger.SendMessage(TestMessageLevel.Informational, $"NextUnit: Found {descriptors.Count} {descriptorLabel} descriptors");

        SendTestCases(expand(descriptors), source, discoverySink);
    }

    private static void SendTestCases(
        IEnumerable<TestCaseDescriptor> testCases,
        string source,
        ITestCaseDiscoverySink discoverySink)
    {
        foreach (var vsTestCase in testCases.Select(tc => VSTestCaseFactory.Create(tc, source)))
        {
            discoverySink.SendTestCase(vsTestCase);
        }
    }
}
