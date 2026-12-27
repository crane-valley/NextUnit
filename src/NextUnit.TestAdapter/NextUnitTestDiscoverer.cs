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

                    // Intentionally catch broadly to prevent a single bad assembly from
                    // aborting discovery of all test sources, but preserve full diagnostics
                    AdapterDiagnostics.ReportSourceFailure(logger, "discovering tests", source, ex);
                }
            }
        }
        finally
        {
            // Every source has been reported by now, so nothing can still enumerate a data source the
            // expansion above instantiated.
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

        // Get TestCases property
        var testCases = RegistryDescriptorReader.ReadDescriptors<TestCaseDescriptor>(registryType, "TestCases");
        if (testCases is null)
        {
            logger.SendMessage(TestMessageLevel.Warning, "NextUnit: TestCases property not found or returned null");
            return;
        }

        logger.SendMessage(TestMessageLevel.Informational, $"NextUnit: Found {testCases.Count} static test cases");
        SendTestCases(testCases, source, discoverySink);

        // Discovery reports every descriptor, unfiltered: VSTest asks for the full list once and
        // applies its own filtering when the user later selects tests to run.
        //
        // CancellationToken.None is passed explicitly rather than by omission: ITestDiscoverer has
        // no cancellation contract at all -- unlike ITestExecutor, which owns a Cancel() call and
        // therefore a token to hand down -- so there is genuinely nothing to route here. An
        // asynchronous data source that blocks forever will block VSTest discovery. Under
        // Microsoft.Testing.Platform the request token flows all the way through, and that is the
        // path NextUnit's own runner uses.
        //
        // A source declared with DeferredEnumeration is reported as one placeholder test instead of
        // one test per row; the expander decides that, so nothing here has to. Selecting the
        // placeholder in an IDE runs every row of the source.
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
