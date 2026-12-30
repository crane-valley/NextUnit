using Microsoft.VisualStudio.TestPlatform.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Adapter;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Logging;
using NextUnit.Internal;

namespace NextUnit.TestAdapter;

/// <summary>
/// VSTest adapter for executing NextUnit tests.
/// </summary>
/// <remarks>
/// Session-scoped lifecycle hooks are a known limitation of this adapter: it runs assembly-scoped
/// <c>[Before]</c> and <c>[After]</c> hooks only, so <c>[Before(LifecycleScope.Session)]</c> and
/// <c>[After(LifecycleScope.Session)]</c> do not run under VSTest. They do run under
/// Microsoft.Testing.Platform. VSTest executes per assembly and has no session boundary to map them
/// onto, so wiring them would require choosing between once-per-session and once-per-assembly
/// semantics; that choice is deferred until a concrete need defines it.
/// <para>
/// Shared data source instances are not deferred the same way: they hold resources rather than user
/// code, so the end of a run stands in for the end of a session and <see cref="SharedInstanceCleanup"/>
/// releases them there.
/// </para>
/// <para>
/// Source-based VSTest filters are evaluated against expanded test cases. Data providers still run
/// to determine row names and row-level traits, even when the filter excludes every row. Use
/// explicitly selected test cases to avoid unrelated providers. Deferred sources are filtered by
/// their discovery placeholder and retain their documented whole-source execution granularity.
/// </para>
/// </remarks>
[ExtensionUri(ExecutorUri)]
public sealed class NextUnitTestExecutor : ITestExecutor
{
    /// <summary>
    /// The executor URI used to identify this adapter.
    /// </summary>
    public const string ExecutorUri = "executor://NextUnitTestExecutor/v1";

    private readonly Lock _runGate = new();
    private DiscoveryCancellation? _cancellation;
    private bool _cancelling;

    private DiscoveryCancellation BeginRun()
    {
        lock (_runGate)
        {
            if (_cancellation is not null)
            {
                throw new InvalidOperationException("This executor already has an active test run.");
            }
            _cancellation = new DiscoveryCancellation();
            return _cancellation;
        }
    }

    private void EndRun()
    {
        lock (_runGate)
        {
            if (!_cancelling)
            {
                _cancellation!.Dispose();
            }
            _cancellation = null;
            _cancelling = false;
        }
    }

    /// <summary>
    /// Runs all tests from the specified sources.
    /// </summary>
    public void RunTests(
        IEnumerable<string>? sources,
        IRunContext? runContext,
        IFrameworkHandle? frameworkHandle)
    {
        if (sources == null || frameworkHandle == null)
        {
            return;
        }

        var cancellation = BeginRun();
        using var scope = cancellation.Enter();
        var cancellationToken = cancellation.Token;
        var store = new SharedInstanceStore(cancellationToken);

        try
        {
            ITestCaseFilterExpression? testFilter;
            try
            {
                testFilter = runContext?.GetTestCaseFilter(
                    VSTestCaseFactory.SupportedFilterProperties,
                    VSTestCaseFactory.GetFilterProperty);
            }
            catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                frameworkHandle.SendMessage(TestMessageLevel.Error, $"NextUnit: Could not read test filter: {Diagnostics.Describe(ex)}");
                return;
            }

            foreach (var source in sources)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    RunTestsInAssembly(source, null, frameworkHandle, cancellationToken, store, testFilter);
                }
                catch (OperationCanceledException ex) when (
                    !ExceptionHelper.IsCriticalFailure(ex) && RunCancellationClassifier.IsRunCancellation(ex, cancellationToken))
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (ExceptionHelper.IsCriticalFailure(ex))
                    {
                        throw;
                    }

                    // Intentionally catch broadly to prevent a single bad assembly from
                    // aborting execution of all test sources, but preserve full diagnostics
                    AdapterDiagnostics.ReportSourceFailure(frameworkHandle, "running tests", source, ex);
                }
            }
        }
        finally
        {
            // The whole run is the session equivalent here: VSTest has no session boundary, but the
            // end of the run is the point past which no test can still reach a shared instance. Every
            // source is covered at once rather than one at a time, because a PerSession instance is
            // keyed by data source type alone, so two sources referencing one shared library share it.
            try
            {
                SharedInstanceCleanup.Run(frameworkHandle, store);
            }
            finally
            {
                EndRun();
            }
        }
    }

    /// <summary>
    /// Runs the specified tests.
    /// </summary>
    public void RunTests(
        IEnumerable<TestCase>? tests,
        IRunContext? runContext,
        IFrameworkHandle? frameworkHandle)
    {
        if (tests == null || frameworkHandle == null)
        {
            return;
        }

        var cancellation = BeginRun();
        using var scope = cancellation.Enter();
        var cancellationToken = cancellation.Token;
        var store = new SharedInstanceStore(cancellationToken);

        // GroupBy buffers its entire input before the first group is visible.
        var testsBySource = tests.TakeWhile(_ => !cancellationToken.IsCancellationRequested).GroupBy(t => t.Source);

        try
        {
            foreach (var sourceGroup in testsBySource)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    var testIds = sourceGroup.Select(t => t.FullyQualifiedName).ToHashSet();
                    RunTestsInAssembly(sourceGroup.Key, testIds, frameworkHandle, cancellationToken, store, selectedTests: sourceGroup);
                }
                catch (OperationCanceledException ex) when (
                    !ExceptionHelper.IsCriticalFailure(ex) && RunCancellationClassifier.IsRunCancellation(ex, cancellationToken))
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (ExceptionHelper.IsCriticalFailure(ex))
                    {
                        throw;
                    }

                    // Intentionally catch broadly to prevent a single bad assembly from
                    // aborting execution of all test sources, but preserve full diagnostics
                    AdapterDiagnostics.ReportSourceFailure(frameworkHandle, "running tests", sourceGroup.Key, ex);
                }
            }
        }
        finally
        {
            // The whole run is the session equivalent here: VSTest has no session boundary, but the
            // end of the run is the point past which no test can still reach a shared instance. Every
            // source is covered at once rather than one at a time, because a PerSession instance is
            // keyed by data source type alone, so two sources referencing one shared library share it.
            try
            {
                SharedInstanceCleanup.Run(frameworkHandle, store);
            }
            finally
            {
                EndRun();
            }
        }
    }

    /// <summary>
    /// Cancels the test run.
    /// </summary>
    public void Cancel()
    {
        DiscoveryCancellation source;
        lock (_runGate)
        {
            if (_cancellation is null || _cancelling)
            {
                return;
            }
            source = _cancellation;
            _cancelling = true;
        }

        // Callbacks can finish the run synchronously. The last participant disposes its source.
        try
        {
            source.Cancel();
        }
        finally
        {
            lock (_runGate)
            {
                if (ReferenceEquals(_cancellation, source))
                {
                    _cancelling = false;
                }
                else
                {
                    source.Dispose();
                }
            }
        }
    }

    private static void RunTestsInAssembly(
        string source,
        HashSet<string>? testIdsToRun,
        IFrameworkHandle frameworkHandle,
        CancellationToken cancellationToken,
        SharedInstanceStore store,
        ITestCaseFilterExpression? testFilter = null,
        IEnumerable<TestCase>? selectedTests = null)
    {
        var registryType = RegistryDescriptorReader.TryResolveRegistryType(source, frameworkHandle);
        if (registryType is null)
        {
            if (selectedTests is not null)
            {
                var message = DiagnosticPolicy.Shared
                    ? "NextUnit: Cannot load the registry for selected tests. Refresh test discovery."
                    : $"NextUnit: Cannot load the registry for selected tests in '{source}'. Refresh test discovery.";
                frameworkHandle.SendMessage(TestMessageLevel.Error, message);
                ReportBlockedSelection(selectedTests, frameworkHandle, _ => message, cancellationToken);
            }
            return;
        }

        var allTestCases = new List<TestCaseDescriptor>();
        var testCases = RegistryDescriptorReader.ReadDescriptors<TestCaseDescriptor>(registryType, "TestCases");
        if (testCases is not null)
        {
            allTestCases.AddRange(testCases);
        }

        // An exact static ID can also be a dynamic overload's base ID. Only unresolved
        // selections should trigger expansion, including any rows selected alongside it.
        var dynamicIds = testIdsToRun?.ToHashSet(StringComparer.Ordinal);
        dynamicIds?.ExceptWith(allTestCases.Select(test => test.Id.Value));
        var selectedDescriptorIds = dynamicIds is null ? null : BuildSelectedDescriptorIds(dynamicIds);
        var selectedSourceIds = dynamicIds is null ? null : BuildSelectedSourceIds(dynamicIds);

        // The run token is threaded into [TestData] expansion so an asynchronous data source is
        // interruptible; TestDataExpander does the blocking drain that this synchronous contract
        // requires, in one documented place rather than here.
        //
        // A deferred source still yields only its placeholder here, which is what makes the
        // testIdsToRun filter below work: discovery published that same placeholder id, so it is the
        // id the user can have selected. The execution engine replaces the placeholder with the real
        // rows once the selection has been applied.
        AddExpandedTests<TestDataDescriptor>(
            registryType,
            "TestDataDescriptors",
            selectedDescriptorIds,
            descriptor => descriptor.BaseId,
            descriptor => descriptor.IsExplicit,
            RegistryDescriptorReader.CreateTestDataExpander(registryType, cancellationToken),
            allTestCases,
            descriptor => IsSelectedTestDataSource(descriptor, dynamicIds, selectedSourceIds));

        AddExpandedTests<ClassDataSourceDescriptor>(
            registryType,
            "ClassDataSourceDescriptors",
            selectedDescriptorIds,
            descriptor => descriptor.BaseId,
            descriptor => descriptor.IsExplicit,
            RegistryDescriptorReader.CreateClassDataSourceExpander(registryType, store),
            allTestCases);

        AddExpandedTests<CombinedDataSourceDescriptor>(
            registryType,
            "CombinedDataSourceDescriptors",
            selectedDescriptorIds,
            descriptor => descriptor.BaseId,
            descriptor => descriptor.IsExplicit,
            RegistryDescriptorReader.CreateCombinedExpander(registryType, store),
            allTestCases);

        // Filter tests if specific tests were requested
        if (testIdsToRun != null)
        {
            // Derived once rather than rescanned per placeholder: a selection can hold thousands of
            // ids, and matching each placeholder against all of them would grow with the product.
            var selectedRowGroupIds = BuildSelectedRowGroupIds(testIdsToRun);

            allTestCases = allTestCases
                .Where(t => testIdsToRun.Contains(t.Id.Value) || StandsForSelectedRow(t, selectedRowGroupIds))
                .ToList();

            var matched = allTestCases.Select(test => test.Id.Value).ToHashSet(StringComparer.Ordinal);
            var deferred = allTestCases.Where(test => test.DeferredDataSource is not null)
                .Select(test => test.Id.Value).ToHashSet(StringComparer.Ordinal);
            var missingReference = false;
            Dictionary<string, string>? missing = null;
            foreach (var id in testIdsToRun)
            {
                if (matched.Contains(id))
                {
                    continue;
                }

                // A pinned version can never be satisfied by running an entire deferred group.
                var group = GetRowGroupId(id);
                var versioned = group is not null && id.AsSpan(group.Length).StartsWith(TestDataRequest.SuffixStart, StringComparison.Ordinal);
                if (versioned || group is null || !deferred.Contains(group))
                {
                    missingReference |= versioned;
                    var message = DiagnosticPolicy.Shared
                        ? "NextUnit: Selected test was not found. Refresh test discovery."
                        : $"NextUnit: Selected test '{id}' was not found in '{source}'. Refresh test discovery.";
                    (missing ??= new(StringComparer.Ordinal)).Add(id, message);
                    frameworkHandle.SendMessage(TestMessageLevel.Error, message);
                }
            }
            if (missingReference)
            {
                ReportBlockedSelection(selectedTests!, frameworkHandle,
                    selected => missing!.GetValueOrDefault(selected.FullyQualifiedName), cancellationToken);
                return;
            }
        }
        else
        {
            // When running all tests (no specific selection), exclude explicit tests by default
            // This matches the behavior of the Platform CLI without --explicit flag
            // Users can still run explicit tests by selecting them specifically in Test Explorer
            allTestCases = allTestCases.Where(t => !t.IsExplicit).ToList();
        }

        if (testFilter is not null)
        {
            // A descriptor's names and traits are incomplete: TestDataRow can supply both, so a
            // representative descriptor match cannot safely exclude a source before enumeration.
            allTestCases = allTestCases.Where(test => VSTestCaseFactory.Matches(test, source, testFilter)).ToList();
        }

        // Create execution engine and run tests
        var engine = new TestExecutionEngine();
        var sink = new VSTestResultSink(frameworkHandle, source);

        // Get global assembly lifecycle methods from the registry
        var globalBeforeAssembly = AssemblyLoader.GetStaticPropertyValue<LifecycleMethodDelegate[]>(
            registryType, "GlobalBeforeAssemblyMethods");
        var globalAfterAssembly = AssemblyLoader.GetStaticPropertyValue<LifecycleMethodDelegate[]>(
            registryType, "GlobalAfterAssemblyMethods");
        engine.SetGlobalAssemblyLifecycle(globalBeforeAssembly, globalAfterAssembly);

        // A test can capture the context before the engine reaches its first await.
        if (SynchronizationContext.Current is not null || TaskScheduler.Current != TaskScheduler.Default)
        {
            Task.Run(() => engine.RunAsync(allTestCases, sink, cancellationToken)).GetAwaiter().GetResult();
            return;
        }
        engine.RunAsync(allTestCases, sink, cancellationToken).GetAwaiter().GetResult();
    }

    private static void ReportBlockedSelection(
        IEnumerable<TestCase> selectedTests, IFrameworkHandle handle,
        Func<TestCase, string?> getError, CancellationToken cancellationToken)
    {
        foreach (var selected in selectedTests)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var error = getError(selected);
            var test = DiagnosticPolicy.Shared ? VSTestCaseFactory.ForUnresolvedSelection(selected) : selected;
            handle.RecordResult(new TestResult(test)
            {
                Outcome = error is not null
                    ? Microsoft.VisualStudio.TestPlatform.ObjectModel.TestOutcome.Failed
                    : Microsoft.VisualStudio.TestPlatform.ObjectModel.TestOutcome.Skipped,
                ErrorMessage = error ?? "A selected test data reference is missing. Refresh test discovery."
            });
        }
    }

    private static void AddExpandedTests<TDescriptor>(
        Type registryType,
        string propertyName,
        HashSet<string>? selectedDescriptorIds,
        Func<TDescriptor, string> baseIdSelector,
        Func<TDescriptor, bool> isExplicitSelector,
        Func<IEnumerable<TDescriptor>, IEnumerable<TestCaseDescriptor>> expand,
        List<TestCaseDescriptor> destination,
        Func<TDescriptor, bool>? shouldExpand = null)
    {
        var descriptors = RegistryDescriptorReader.ReadDescriptors<TDescriptor>(registryType, propertyName);
        if (descriptors is null)
        {
            return;
        }

        var descriptorsToExpand = RegistryDescriptorReader.SelectDescriptorsToExpand(
            descriptors, selectedDescriptorIds, baseIdSelector, isExplicitSelector);
        if (shouldExpand is not null)
        {
            descriptorsToExpand = descriptorsToExpand.Where(shouldExpand);
        }

        destination.AddRange(expand(descriptorsToExpand.ToList()));
    }

    private static HashSet<string> BuildSelectedSourceIds(HashSet<string> testIdsToRun)
    {
        var sourceIds = BuildSelectedRowGroupIds(testIdsToRun);
        foreach (var testId in testIdsToRun)
        {
            sourceIds.Add(TrimRepeatSuffix(testId));
        }

        return sourceIds;
    }

    private static bool IsSelectedTestDataSource(
        TestDataDescriptor descriptor,
        HashSet<string>? selectedTestIds,
        HashSet<string>? selectedSourceIds)
    {
        if (selectedTestIds is null || selectedTestIds.Contains(descriptor.BaseId))
        {
            return true;
        }

        var sourceType = descriptor.DataSourceType ?? descriptor.TestClass;
        var sourceId = $"{descriptor.BaseId}:{sourceType.FullName}.{descriptor.DataSourceName}";
        return selectedSourceIds!.Contains(sourceId);
    }

    /// <summary>
    /// Reports whether a deferred placeholder stands for one of the rows the user selected.
    /// </summary>
    /// <remarks>
    /// A deferred row's id comes into existence only when a run produces it, but VSTest remembers
    /// the test cases it saw in results, so the user can select one of those rows and run it again.
    /// Discovery still offers nothing but the placeholder, whose id is the row id without its
    /// <c>[index]</c> suffix, so an exact-id filter would drop it and the run would do nothing at
    /// all -- a silent no-op in Test Explorer. Selecting a row therefore reruns its whole group,
    /// which is the documented granularity of a deferred source.
    /// <para>
    /// The deferred check comes first so an ordinary test case, which is selected by its exact id,
    /// can never be pulled into a run by a row id that happens to extend it.
    /// </para>
    /// </remarks>
    internal static bool StandsForSelectedRow(TestCaseDescriptor testCase, HashSet<string> selectedRowGroupIds) =>
        testCase.DeferredDataSource is not null && selectedRowGroupIds.Contains(testCase.Id.Value);

    /// <summary>
    /// Maps every selected row id back to the id of the group it was expanded from.
    /// </summary>
    /// <remarks>
    /// A row id is its group's id followed by an <c>[index]</c> suffix, so dropping the suffix
    /// yields the id discovery published. Selected ids that do not end in such a suffix are not row
    /// ids and contribute nothing; they are already matched exactly by the caller.
    /// <para>
    /// A <c>[Repeat]</c> iteration suffix is dropped first, because a repeated row's id ends in
    /// <c>#n</c> rather than in <c>]</c> and would otherwise not be recognized as a row id at all --
    /// selecting a repeated deferred row would then run nothing, which is the silent no-op this
    /// whole path exists to prevent. Trimming it off an ordinary compile-time repeated case
    /// contributes a group id that no placeholder can carry, since a placeholder id always names its
    /// data source member after a <c>':'</c>.
    /// </para>
    /// </remarks>
    internal static HashSet<string> BuildSelectedRowGroupIds(IEnumerable<string> selectedTestIds)
    {
        var groupIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var selectedId in selectedTestIds)
        {
            if (GetRowGroupId(selectedId) is { } group)
            {
                groupIds.Add(group);
            }
        }

        return groupIds;
    }

    private static string? GetRowGroupId(string selectedId)
    {
        var id = TrimRepeatSuffix(selectedId);
        var start = id.EndsWith(']') ? id.LastIndexOf('[') : -1;
        return start > 0 ? id[..start] : null;
    }

    /// <summary>
    /// Drops the trailing <c>#n</c> a repeated test case id carries.
    /// </summary>
    /// <remarks>
    /// Only a run of digits after the last <c>#</c> is dropped, and only when there is at least one,
    /// so an id whose own text happens to contain a <c>#</c> is left alone.
    /// </remarks>
    private static string TrimRepeatSuffix(string testId)
    {
        var suffixStart = testId.LastIndexOf('#');
        if (suffixStart <= 0 || suffixStart == testId.Length - 1)
        {
            return testId;
        }

        for (var index = suffixStart + 1; index < testId.Length; index++)
        {
            if (!char.IsAsciiDigit(testId[index]))
            {
                return testId;
            }
        }

        return testId.Substring(0, suffixStart);
    }

    internal static HashSet<string> BuildSelectedDescriptorIds(IEnumerable<string> selectedTestIds)
    {
        var descriptorIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var testId in selectedTestIds)
        {
            descriptorIds.Add(testId);

            var separatorIndex = testId.IndexOf(':', StringComparison.Ordinal);
            if (separatorIndex > 0)
            {
                descriptorIds.Add(testId.Substring(0, separatorIndex));
            }
        }

        return descriptorIds;
    }

    private sealed class VSTestResultSink : ITestExecutionSink
    {
        private readonly IFrameworkHandle _frameworkHandle;
        private readonly string _source;

        public VSTestResultSink(IFrameworkHandle frameworkHandle, string source)
        {
            _frameworkHandle = frameworkHandle;
            _source = source;
        }

        public Task ReportPassedAsync(TestCaseDescriptor test, TestResultDetails details = default) =>
            RecordResult(test, Microsoft.VisualStudio.TestPlatform.ObjectModel.TestOutcome.Passed, details);

        public Task ReportFailedAsync(TestCaseDescriptor test, AssertionFailedException ex, TestResultDetails details = default) =>
            RecordFailure(test, ex, details);

        public Task ReportErrorAsync(TestCaseDescriptor test, Exception ex, TestResultDetails details = default) =>
            RecordFailure(test, ex, details);

        private Task RecordFailure(TestCaseDescriptor test, Exception ex, TestResultDetails details) =>
            RecordResult(test, Microsoft.VisualStudio.TestPlatform.ObjectModel.TestOutcome.Failed, details,
                DiagnosticPolicy.Shared ? DiagnosticPolicy.Omitted : Diagnostics.Message(ex), Diagnostics.StackTrace(ex));

        public Task ReportSkippedAsync(TestCaseDescriptor test, TestResultDetails details = default) =>
            RecordResult(
                test,
                Microsoft.VisualStudio.TestPlatform.ObjectModel.TestOutcome.Skipped,
                details,
                errorMessage: DiagnosticPolicy.Shared ? DiagnosticPolicy.Omitted : test.SkipReason ?? "Test was skipped");

        /// <summary>
        /// Records one outcome against the VSTest framework handle.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Traits are attached to the result's test case even though discovery already sent them for
        /// every test it reported. A deferred data source's rows are not among those: their ids come
        /// into existence during the run, so VSTest has no trait information for them at all, and
        /// omitting traits here would drop their categories and tags entirely. Repeating the traits
        /// for an already-discovered test costs a handful of properties and keeps every result
        /// self-describing regardless of when its test case first appeared.
        /// </para>
        /// </remarks>
        private Task RecordResult(
            TestCaseDescriptor test,
            Microsoft.VisualStudio.TestPlatform.ObjectModel.TestOutcome outcome,
            TestResultDetails details,
            string? errorMessage = null,
            string? errorStackTrace = null)
        {
            var vsTestCase = VSTestCaseFactory.Create(test, _source);
            var result = new TestResult(vsTestCase)
            {
                Outcome = outcome,
                ErrorMessage = errorMessage,
                ErrorStackTrace = errorStackTrace,
                Duration = details.Duration
            };
            if (details.WasExecuted)
            {
                result.StartTime = details.StartTime;
                result.EndTime = details.EndTime;
            }

            if (details.Output is { Length: > 0 } output)
            {
                result.Messages.Add(new TestResultMessage(TestResultMessage.StandardOutCategory, output));
            }

            AttachArtifacts(result, details.Artifacts);
            _frameworkHandle.RecordResult(result);
            return Task.CompletedTask;
        }

        private static Uri? ToFileUri(string filePath)
        {
            var path = Path.GetFullPath(filePath);
            if (OperatingSystem.IsWindows())
            {
                // System.Uri cannot parse the extended-length Windows prefix.
                if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
                {
                    path = @"\\" + path[8..];
                }
                else if (path.StartsWith(@"\\?\", StringComparison.Ordinal) && path.Length > 5 && path[5] == ':')
                {
                    path = path[4..];
                }
            }
            return Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile ? uri : null;
        }

        private static void AttachArtifacts(TestResult result, IReadOnlyList<Artifact>? artifacts)
        {
            if (artifacts is null || artifacts.Count == 0)
            {
                return;
            }

            var attachmentSet = new AttachmentSet(
                new Uri("nextunit://test-artifacts"),
                "NextUnit Test Artifacts");

            foreach (var artifact in artifacts)
            {
                if (!File.Exists(artifact.FilePath) || ToFileUri(artifact.FilePath) is not { } uri)
                {
                    result.Messages.Add(new TestResultMessage(
                        TestResultMessage.AdditionalInfoCategory,
                        $"Artifact unavailable at reporting time: {artifact.Description ?? Path.GetFileName(artifact.FilePath)} ({artifact.FilePath})"));
                    continue;
                }

                attachmentSet.Attachments.Add(new UriDataAttachment(
                    uri,
                    artifact.Description ?? Path.GetFileName(artifact.FilePath)));
            }

            if (attachmentSet.Attachments.Count != 0)
            {
                result.Attachments.Add(attachmentSet);
            }
        }
    }
}
