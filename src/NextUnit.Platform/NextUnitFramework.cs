using Microsoft.Testing.Extensions.TrxReport.Abstractions;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.TestFramework;
using Microsoft.Testing.Platform.Messages;
using Microsoft.Testing.Platform.Requests;
using Microsoft.Testing.Platform.TestHost;
using NextUnit.Internal;

namespace NextUnit.Platform;

internal sealed class NextUnitFramework :
    ITestFramework,
    IDataProducer,
    IDisposable
{
    private readonly bool _listJson;
    private readonly TestExecutionEngine _engine = new();

    // The memoized value is the build task, because nothing may be awaited while the lock is held.
    private readonly Lock _testCasesGate = new();
    // Its own token source: an unfinished build ends when its last waiter leaves, not with one request.
    private TestCaseBuild? _currentBuild;
    private PreparedRun? _singleRun;
    private readonly string? _singleCliUid;
    private readonly TestFilterConfiguration _filterConfig;
    private readonly string? _replayUid;
    private readonly ReplayBatch? _batch;
    private readonly HashSet<string>? _filteredUids;
    private readonly bool _guardPositions;
    private readonly TestSelectionList? _selectionList;
    private readonly TestRunReport? _report;
    private readonly NextUnitTrxCapability? _trx;

    private readonly SessionLifecycleRunner _sessionHooks;
    private sealed record DiscoveryFailure(string Message, bool DuringRequest);
    private volatile DiscoveryFailure? _discoveryError;
    private bool _assemblyLifecycleInitialized;
    private bool _disposed;

    public NextUnitFramework(
        ITestFrameworkCapabilities capabilities,
        IServiceProvider services)
    {
        _sessionHooks = new SessionLifecycleRunner(CloseBuildAsync);
        var options = services.GetService(typeof(ICommandLineOptions)) as ICommandLineOptions;
        _listJson = NextUnitCommandLineOptionsProvider.IsJsonListing(options);
        _batch = NextUnitCommandLineOptionsProvider.GetReplayBatch(options);
        _replayUid = NextUnitCommandLineOptionsProvider.GetReplayUid(options);
        var (jsonPath, htmlPath, listPath) = NextUnitCommandLineOptionsProvider.GetReportPaths(options);
        if (listPath is not null)
        {
            _selectionList = new TestSelectionList(listPath);
        }
        else if (jsonPath is not null || htmlPath is not null)
        {
            _report = new TestRunReport(jsonPath, htmlPath);
        }

        if (options is not null && NextUnitCommandLineOptionsProvider.GetFilteredUids(options) is { } uids)
        {
            _filteredUids = uids.ToHashSet(StringComparer.Ordinal);
            // The SDK passes both server flags even for a single dotnet test invocation.
            if (uids is [var uid] && (!options.IsOptionSet("server") || options.IsOptionSet("dotnet-test-pipe")))
            {
                _singleCliUid = uid;
            }
            _guardPositions = _report is not null
                || (AppContext.TryGetSwitch("NextUnit.GuardPositionalUids", out var guard) && guard);
        }

        _trx = capabilities?.Capabilities.OfType<NextUnitTrxCapability>().SingleOrDefault();
        _filterConfig = TestFilterConfigurationLoader.Load(services);
    }

    public string Uid => "NextUnit.Framework";

    public string Version => PlatformVersion.Value;

    public string DisplayName => "NextUnit";

    public string Description => "Next-gen .NET 10 test framework built on Microsoft.Testing.Platform";

    public Task<bool> IsEnabledAsync() => Task.FromResult(true);

    public Type[] DataTypesProduced =>
    [
        typeof(TestNodeUpdateMessage)
    ];

    public Task<CreateTestSessionResult> CreateTestSessionAsync(CreateTestSessionContext context) =>
        CreateTestSessionAsync(context.CancellationToken);

    // CreateTestSessionContext has no public constructor, so tests can only call this overload.
    internal async Task<CreateTestSessionResult> CreateTestSessionAsync(CancellationToken cancellationToken)
    {
        // A session whose filter matches nothing returns below without ever reaching session setup.
        _sessionHooks.ThrowIfSessionClosed();
        cancellationToken.ThrowIfCancellationRequested();

        // The host can still send a request after a failed create, and a failed source must not be read again.
        if (_discoveryError is { } previous)
        {
            return new CreateTestSessionResult { IsSuccess = false, ErrorMessage = previous.Message };
        }

        PreparedRun? prepared;
        IReadOnlyList<TestCaseDescriptor> testCases;
        try
        {
            prepared = PrepareSingleRun(cancellationToken);
            testCases = prepared?.Cases ?? await GetTestCasesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsDiscoveryFailure(ex, cancellationToken))
        {
            var errorMessage = _discoveryError?.Message ?? RecordDiscoveryFailure(ex, duringRequest: false);
            return new CreateTestSessionResult { IsSuccess = false, ErrorMessage = errorMessage };
        }

        if (testCases.Count == 0)
        {
            return new CreateTestSessionResult { IsSuccess = true };
        }

        var setupReturned = false;
        try
        {
            var error = await _sessionHooks.RunSetupOnceAsync(cancellationToken).ConfigureAwait(false);
            setupReturned = true;

            return error is null
                ? new CreateTestSessionResult { IsSuccess = true }
                : new CreateTestSessionResult { IsSuccess = false, ErrorMessage = error };
        }
        finally
        {
            if (prepared is not null)
            {
                lock (_testCasesGate)
                {
                    prepared.EndSetup(setupReturned || _sessionHooks.HasFinalSetupOutcome);
                }
            }
        }
    }

    public async Task ExecuteRequestAsync(ExecuteRequestContext context)
    {
        switch (context.Request)
        {
            case DiscoverTestExecutionRequest discover:
                await DiscoverAsync(discover.Session.SessionUid, context.MessageBus, context.CancellationToken, discover.Filter).ConfigureAwait(false);
                break;

            case RunTestExecutionRequest run:
                await RunAsync(run.Session.SessionUid, context.MessageBus, context.CancellationToken, run.Filter).ConfigureAwait(false);
                break;
        }

        context.Complete();
    }

    public Task<CloseTestSessionResult> CloseTestSessionAsync(CloseTestSessionContext context) =>
        CloseTestSessionAsync(context.CancellationToken);

    // CloseTestSessionContext has no public constructor, so tests can only call this overload.
    internal async Task<CloseTestSessionResult> CloseTestSessionAsync(CancellationToken cancellationToken)
    {
        string? error;
        try
        {
            error = await _sessionHooks.RunTeardownAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_report is not null)
        {
            _report?.SavePartialReport();
            throw;
        }

        if (_discoveryError is { DuringRequest: true } late)
        {
            error = error is null ? late.Message : error + Environment.NewLine + late.Message;
        }
        else if (_discoveryError is null && _sessionHooks.SetupFailure is null && _batch is { IsComplete: false })
        {
            error = error is null ? ReplayBatch.IncompleteError : error + Environment.NewLine + ReplayBatch.IncompleteError;
        }

        try
        {
            _report?.Complete(sessionFailed: error is not null);
        }
        catch (Exception ex) when (!IsCriticalFailure(ex))
        {
            var failure = $"NextUnit could not save the test report: {Diagnostics.Describe(ex)}";
            error = error is null ? failure : error + Environment.NewLine + failure;
        }

        if (_selectionList is not null && error is null && _discoveryError is null && _sessionHooks.SetupFailure is null)
        {
            try
            {
                _selectionList.Save(cancellationToken);
            }
            catch (Exception ex) when (!IsCriticalFailure(ex) &&
                !(ex is OperationCanceledException canceled && RunCancellationClassifier.IsRunCancellation(canceled, cancellationToken)))
            {
                error = $"NextUnit could not save the selection list: {Diagnostics.Describe(ex)}";
            }
        }

        return error is null
            ? new CloseTestSessionResult { IsSuccess = true }
            : new CloseTestSessionResult { IsSuccess = false, ErrorMessage = error };
    }

    private async Task<IReadOnlyList<TestCaseDescriptor>> GetTestCasesAsync(CancellationToken cancellationToken) =>
        (await GetOrBuildCasesAsync(usePreparedRun: false, cancellationToken).ConfigureAwait(false)).Cases;

    // A concurrent setup retry must never turn this partial selection into an executable full run.
    private readonly record struct CaseSelection(IReadOnlyList<TestCaseDescriptor> Cases, Exception? SetupFailure = null);

    private async ValueTask<CaseSelection> GetOrBuildCasesAsync(
        bool usePreparedRun, CancellationToken cancellationToken)
    {
        TestCaseBuild build;
        bool delayedDiscovery;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Task opening;
            lock (_testCasesGate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_singleRun?.Opening is { } pending)
                {
                    opening = pending.Task;
                }
                else
                {
                    delayedDiscovery = _singleRun is not null;
                    if (_singleRun is { } prepared)
                    {
                        if (_discoveryError is not null)
                        {
                            return new CaseSelection([]);
                        }

                        var failure = _sessionHooks.SetupFailure;
                        if (failure is not null || _sessionHooks.SkipReason is not null
                            || (usePreparedRun && _currentBuild is null))
                        {
                            return new CaseSelection(prepared.Cases, failure);
                        }
                    }

                    build = AcquireBuild(delayedDiscovery);
                    break;
                }
            }

            await opening.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            // Binding the build to one request would let its cancellation abort an unrelated run.
            var result = await build.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return new CaseSelection(result, _sessionHooks.SetupFailure);
        }
        catch (Exception ex) when (delayedDiscovery && IsDiscoveryFailure(ex, cancellationToken)
            && !(ex is OperationCanceledException canceled
                && RunCancellationClassifier.IsRunCancellation(canceled, build.Store.CancellationToken)))
        {
            throw new InvalidOperationException(RecordDiscoveryFailure(ex, duringRequest: true));
        }
        finally
        {
            ReleaseBuild(build);
        }
    }

    private TestCaseBuild AcquireBuild(bool delayedDiscovery)
    {
        TestCaseBuild? failed = null;
        // A build can fail after its caller has left. A late failure belongs to the whole session, so other
        // requests must see it instead of retrying the providers.
        if (!delayedDiscovery && _currentBuild is { Task: { IsCompleted: true, IsCompletedSuccessfully: false } })
        {
            failed = _currentBuild;
            _currentBuild = null;
        }

        if (_currentBuild is null)
        {
            var cancellation = new DiscoveryCancellation();

            var store = new SharedInstanceStore(cancellation.Token);
            var registry = _singleRun?.Registry ?? GeneratedTestRegistryStore.Current;
            // Task.Run also moves the synchronous prefix out: providers must never execute under this gate.
            _currentBuild = new TestCaseBuild(cancellation, store, Task.Run(async () =>
            {
                // Failed sources are retired before their exclusive resources are opened again.
                if (failed is not null)
                {
                    await ReleaseDetachedAsync(failed).ConfigureAwait(false);
                }
                return await cancellation.RunAsync(() => BuildTestCasesAsync(store, registry)).ConfigureAwait(false);
            }));
        }

        _currentBuild.Waiters++;
        return _currentBuild;
    }

    private void ReleaseBuild(TestCaseBuild build)
    {
        DiscoveryCancellation? abandoned = null;
        DiscoveryCancellation? finished = null;

        lock (_testCasesGate)
        {
            if (--build.Waiters == 0)
            {
                var cancellation = build.TakeCancellation();

                if (build.Task.IsCompleted)
                {
                    finished = cancellation;
                }
                else
                {
                    abandoned = cancellation;

                    if (ReferenceEquals(_currentBuild, build))
                    {
                        _currentBuild = null;
                    }
                }
            }
        }

        finished?.Dispose();

        if (abandoned is not null)
        {
            Abandon(build, abandoned);
        }
    }

    private sealed class TestCaseBuild
    {
        private DiscoveryCancellation? _cancellation;

        public TestCaseBuild(DiscoveryCancellation cancellation, SharedInstanceStore store, Task<IReadOnlyList<TestCaseDescriptor>> task)
        {
            Store = store;
            _cancellation = cancellation;
            Task = task;
        }

        public SharedInstanceStore Store { get; }

        public Task<IReadOnlyList<TestCaseDescriptor>> Task { get; }

        public int Waiters { get; set; }

        // The last waiter and Dispose can both end one build, so only one of them gets the source.
        public DiscoveryCancellation? TakeCancellation()
        {
            var cancellation = _cancellation;
            _cancellation = null;
            return cancellation;
        }
    }

    // Cancel() wraps callback failures in an AggregateException, which is itself never critical.
    private static bool IsCriticalFailure(Exception exception) =>
        ExceptionHelper.IsCriticalFailure(exception);

    private static void Abandon(TestCaseBuild build, DiscoveryCancellation? cancellation)
    {
        var callbacks = CancelAsync(cancellation);
        AbandonedWork.Observe(Task.Run(async () =>
        {
            using (cancellation)
            {
                try
                {
                    await callbacks.ConfigureAwait(false);
                }
                finally
                {
                    await ReleaseDetachedAsync(build).ConfigureAwait(false);
                }
            }
        }));

        static async Task CancelAsync(DiscoveryCancellation? source)
        {
            if (source is null)
            {
                return;
            }

            try
            {
                await source.CancelAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (!IsCriticalFailure(ex))
            {
                Diagnostics.SafeWriteError("Failed to cancel abandoned discovery", ex);
            }
        }
    }

    private static async Task ReleaseDetachedAsync(TestCaseBuild build)
    {
        await ((Task)build.Task).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        try
        {
            await build.Store.DisposeAllAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (!IsCriticalFailure(ex))
        {
            Diagnostics.SafeWriteError("Failed to dispose abandoned data sources", ex);
        }
    }

    private SharedInstanceStore? DetachBuild()
    {
        TestCaseBuild? build;
        DiscoveryCancellation? cancellation;
        lock (_testCasesGate)
        {
            _disposed = true;
            _singleRun?.Opening?.TrySetCanceled();
            _singleRun = null;
            build = _currentBuild;
            _currentBuild = null;
            cancellation = build?.TakeCancellation();
        }

        if (build is null)
        {
            return null;
        }
        if (!build.Task.IsCompleted)
        {
            Abandon(build, cancellation);
            return null;
        }
        cancellation?.Dispose();
        _ = build.Task.Exception;
        return build.Store;
    }

    private ValueTask CloseBuildAsync() => DetachBuild()?.DisposeAllAsync() ?? ValueTask.CompletedTask;

    public void Dispose()
    {
        try
        {
            DetachBuild()?.DisposeAll();
        }
        catch (Exception ex) when (!IsCriticalFailure(ex))
        {
            Diagnostics.SafeWriteError("Failed to dispose shared data sources", ex);
        }

        _report?.SavePartialReport();
    }

    private static bool IsDiscoveryFailure(Exception ex, CancellationToken cancellationToken) =>
        !IsCriticalFailure(ex) &&
        !(ex is OperationCanceledException canceled && RunCancellationClassifier.IsRunCancellation(canceled, cancellationToken));

    private string RecordDiscoveryFailure(Exception ex, bool duringRequest)
    {
        var failure = RunCancellationClassifier.ToFailure(ex,
            "Test discovery threw OperationCanceledException that does not represent run cancellation.");
        // Shared diagnostics can print fixed guidance, never text from an exception.
        var detail = failure switch
        {
            TestSelection.SharedPositionException => TestSelection.SharedPositionError,
            ReplayBatch.SharedSelectionException => ReplayBatch.SharedDiscoveryError,
            _ => Diagnostics.Describe(failure)
        };
        var message = $"Test discovery failed: {detail}";
        _discoveryError = new DiscoveryFailure(message, duringRequest);
        return message;
    }

    private sealed class PreparedRun(IGeneratedTestRegistry registry, TestCaseDescriptor test)
    {
        private int _openers;
        private bool _hasOutcome;

        public IGeneratedTestRegistry Registry { get; } = registry;
        public TestCaseDescriptor[] Cases { get; } = [test];
        public TaskCompletionSource? Opening { get; private set; }

        public PreparedRun BeginSetup()
        {
            if (++_openers == 1)
            {
                _hasOutcome = false;
                Opening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            return this;
        }

        public void EndSetup(bool hasOutcome)
        {
            _hasOutcome |= hasOutcome;
            if (--_openers == 0)
            {
                if (_hasOutcome)
                {
                    Opening!.TrySetResult();
                    Opening = null;
                }
                else
                {
                    Opening!.TrySetCanceled();
                }
            }
        }
    }

    private PreparedRun? PrepareSingleRun(CancellationToken cancellationToken)
    {
        if (_singleCliUid is not { } uid)
        {
            return null;
        }

        lock (_testCasesGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_currentBuild is not null)
            {
                return null;
            }

            if (_singleRun is { } prepared)
            {
                return prepared.BeginSetup();
            }
        }

        if (GeneratedTestRegistryStore.Current is not { } registry
            || TestSelection.FindStaticTarget(registry, uid) is not { } test
            || !_filterConfig.ShouldIncludeTest(test.Categories, test.Tags, test.DisplayName, test.IsExplicit, test.TestClass))
        {
            return null;
        }

        lock (_testCasesGate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_currentBuild is not null)
            {
                return null;
            }

            RegisterLifecycle(registry);
            _singleRun ??= new PreparedRun(registry, test);
            return _singleRun.BeginSetup();
        }
    }

    private async Task<IReadOnlyList<TestCaseDescriptor>> BuildTestCasesAsync(
        SharedInstanceStore store, IGeneratedTestRegistry? generatedRegistry)
    {
        var cancellationToken = store.CancellationToken;
        cancellationToken.ThrowIfCancellationRequested();
        if (generatedRegistry is null)
        {
            return _batch is null ? Array.Empty<TestCaseDescriptor>() : _batch.Select([]);
        }

        var replayRows = GetReplayRows();
        var allTestCases = new List<TestCaseDescriptor>();

        allTestCases.AddRange(generatedRegistry.TestCases);

        var testDataDescriptors = SelectDescriptorsToExpand(
            generatedRegistry.TestDataDescriptors,
            td => !td.DeferredEnumeration && CanProvide(td.BaseId, td, TestSelection.CanProvide) &&
                _filterConfig.ShouldExpandDynamicTest(td.Categories, td.Tags, td.DisplayName, td.IsExplicit, td.TestClass));
        if (testDataDescriptors.Count > 0)
        {
            await TestDataExpander.AppendAsync(
                allTestCases, testDataDescriptors, cancellationToken, generatedRegistry.MaxTestCasesPerMethod, replayRows).ConfigureAwait(false);
        }

        // ShouldExpandDynamicTest admits every descriptor once an include filter exists, which would read a
        // source that the user deferred.
        var deferredDescriptors = SelectDescriptorsToExpand(
            generatedRegistry.TestDataDescriptors,
            td => td.DeferredEnumeration && CanProvide(td.BaseId, td, TestSelection.CanProvide) &&
                _filterConfig.ShouldIncludeTest(td.Categories, td.Tags, td.DisplayName, td.IsExplicit, td.TestClass));

        AddFilteredExpansion(
            generatedRegistry.ClassDataSourceDescriptors,
            cd => CanProvide(cd.BaseId, cd, TestSelection.CanProvide) &&
                _filterConfig.ShouldExpandDynamicTest(cd.Categories, cd.Tags, cd.DisplayName, cd.IsExplicit, cd.TestClass),
            descriptors => ClassDataSourceExpander.Expand(descriptors, generatedRegistry.MaxTestCasesPerMethod, store, replayRows),
            allTestCases);

        AddFilteredExpansion(
            generatedRegistry.CombinedDataSourceDescriptors,
            cd => CanProvide(cd.BaseId, cd, TestSelection.CanProvide) &&
                _filterConfig.ShouldExpandDynamicTest(cd.Categories, cd.Tags, cd.DisplayName, cd.IsExplicit, cd.TestClass),
            descriptors => CombinedDataSourceExpander.Expand(descriptors, generatedRegistry.MaxTestCasesPerMethod, store),
            allTestCases);

        allTestCases.RemoveAll(tc => !_filterConfig.ShouldIncludeTest(tc.Categories, tc.Tags, tc.DisplayName, tc.IsExplicit, tc.TestClass));
        if (allTestCases.Count < allTestCases.Capacity / 2)
        {
            allTestCases.TrimExcess();
        }

        // Added after the row filter: its display name names the source, so a name filter would reject it.
        if (deferredDescriptors.Count > 0)
        {
            await TestDataExpander.AppendAsync(
                allTestCases, deferredDescriptors, cancellationToken, generatedRegistry.MaxTestCasesPerMethod).ConfigureAwait(false);
        }

        if (_batch is not null)
        {
            allTestCases = _batch.Select(allTestCases);
        }
        else if (_replayUid is not null)
        {
            allTestCases = [TestSelection.RequireReplay(allTestCases, _replayUid)];
        }
        else if (_filteredUids is not null)
        {
            TestSelection.CheckPositions(allTestCases, _filteredUids, _guardPositions);
        }

        lock (_testCasesGate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RegisterLifecycle(generatedRegistry);
        }

        return allTestCases;
    }

    private ReplayRowSelection? GetReplayRows()
    {
        if ((_batch is null && _replayUid?.Contains(':') != true) ||
            _filterConfig.TestNamePatterns.Count != 0 || _filterConfig.TestNameRegexPatterns.Count != 0)
        {
            return null;
        }

        var skipFormatting = AppContext.TryGetSwitch("NextUnit.SkipUnselectedRowFormatting", out var enabled) && enabled;
        return _batch is not null
            ? _batch.CreateRowSelection(skipFormatting)
            : new ReplayRowSelection([_replayUid!], skipFormatting);
    }

    private void RegisterLifecycle(IGeneratedTestRegistry registry)
    {
        if (!_assemblyLifecycleInitialized)
        {
            _engine.SetGlobalAssemblyLifecycle(registry.GlobalBeforeAssemblyMethods, registry.GlobalAfterAssemblyMethods);
            _sessionHooks.AddMethods(registry.GlobalBeforeSessionMethods, registry.GlobalAfterSessionMethods);
            _assemblyLifecycleInitialized = true;
        }
    }

    private bool CanProvide<T>(string baseId, T source, Func<string?, T, bool> matches) =>
        _batch?.CanProvide(baseId, source, matches) ?? matches(_replayUid, source);

    private static void AddFilteredExpansion<TDescriptor>(
        IReadOnlyList<TDescriptor> descriptors,
        Func<TDescriptor, bool> shouldExpand,
        Func<IEnumerable<TDescriptor>, IEnumerable<TestCaseDescriptor>> expand,
        List<TestCaseDescriptor> destination)
    {
        var filteredDescriptors = SelectDescriptorsToExpand(descriptors, shouldExpand);
        if (filteredDescriptors.Count == 0)
        {
            return;
        }

        destination.AddRange(expand(filteredDescriptors));
    }

    private static List<TDescriptor> SelectDescriptorsToExpand<TDescriptor>(
        IReadOnlyList<TDescriptor> descriptors,
        Func<TDescriptor, bool> shouldExpand) =>
        descriptors.Count == 0
            ? new List<TDescriptor>()
            : descriptors.Where(shouldExpand).ToList();

    // TestSessionContext has no public constructor, so tests can only call this overload.
    internal async Task DiscoverAsync(
        SessionUid sessionUid,
        IMessageBus messageBus,
        CancellationToken cancellationToken,
        ITestExecutionFilter? filter = null)
    {
        _selectionList?.BeginDiscovery();
        var testCases = (await SelectTestCasesAsync(filter, isRun: false, cancellationToken).ConfigureAwait(false)).Cases;

        foreach (var testCase in testCases)
        {
            // Without this property the platform reports an empty assembly and exits with code 8.
            cancellationToken.ThrowIfCancellationRequested();
            var testNode = TestNodeFactory.CreateForDiscovery(
                testCase, includeTrx: _trx?.IsEnabled == true, includeLocation: _listJson);

            await messageBus.PublishAsync(
                this,
                new TestNodeUpdateMessage(
                    sessionUid,
                    testNode)).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();
        }

        _selectionList?.Record(testCases, cancellationToken);
    }

    private async ValueTask<CaseSelection> SelectTestCasesAsync(
        ITestExecutionFilter? filter, bool isRun, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_discoveryError is not null)
        {
            return new CaseSelection([]);
        }

        var usePreparedRun = isRun && _singleCliUid is not null
            && filter is TestNodeUidListFilter { TestNodeUids: [var target] } && target.Value == _singleCliUid;
        var selection = await GetOrBuildCasesAsync(usePreparedRun, cancellationToken).ConfigureAwait(false);
        if (filter is not TestNodeUidListFilter selected)
        {
            return selection;
        }

        var ids = selected.TestNodeUids.Select(uid => uid.Value).ToHashSet(StringComparer.Ordinal);
        _batch?.RequireIncluded(ids);
        if (_replayUid is not null && !ids.Contains(_replayUid))
        {
            throw new InvalidOperationException("The request filter excludes the replay target.");
        }

        return selection with { Cases = selection.Cases.Where(test => ids.Contains(test.Id.Value)).ToArray() };
    }

    internal Task RunAsync(
        SessionUid sessionUid,
        IMessageBus messageBus,
        CancellationToken cancellationToken,
        ITestExecutionFilter filter)
    {
        return _report is null
            ? ExecuteTestsAsync(sessionUid, messageBus, cancellationToken, filter)
            : RunWithReportAsync(_report, sessionUid, messageBus, cancellationToken, filter);
    }

    private Task RunWithReportAsync(
        TestRunReport report,
        SessionUid sessionUid,
        IMessageBus messageBus,
        CancellationToken cancellationToken,
        ITestExecutionFilter filter)
    {
        // The request can arrive while setup still runs, so its failure is recorded only when execution sees it.
        TestRunReport.StartupFailure? startup;
        lock (_testCasesGate)
        {
            startup = _discoveryError is { DuringRequest: false } ? TestRunReport.StartupFailure.Discovery
                : _singleRun is null && _sessionHooks.SetupFailure is not null ? TestRunReport.StartupFailure.Setup : null;
        }
        return report.ObserveAsync(() => ExecuteTestsAsync(sessionUid, messageBus, cancellationToken, filter), cancellationToken, startup);
    }

    private async Task ExecuteTestsAsync(
        SessionUid sessionUid,
        IMessageBus messageBus,
        CancellationToken cancellationToken,
        ITestExecutionFilter filter)
    {
        _batch?.BeginRun();
        CaseSelection selection;
        try
        {
            selection = await SelectTestCasesAsync(filter, isRun: true, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_report is not null && _singleCliUid is not null)
        {
            bool failed;
            lock (_testCasesGate)
            {
                // Rollback failure is permanent even while the last opener is unwinding.
                failed = _sessionHooks.HasRollbackFailure
                    || (_singleRun is { Opening: null } && _sessionHooks.SetupFailure is not null);
            }
            if (failed)
            {
                _report.RecordSetupFailure();
            }
            throw;
        }

        var (testCases, setupFailure) = selection;
        var sink = new MessageBusSink(messageBus, sessionUid, this, _trx?.IsEnabled == true);
        if (setupFailure is { } failure)
        {
            _report?.RecordSetupFailure();
            foreach (var test in testCases)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (test.IsSkipped)
                {
                    await sink.ReportSkippedAsync(test).ConfigureAwait(false);
                }
                else
                {
                    await TestExecutionEngine.ReportFinalExceptionAsync(test, sink, failure, cancellationToken, forceError: true).ConfigureAwait(false);
                }
            }
            cancellationToken.ThrowIfCancellationRequested();

            return;
        }

        if (await _sessionHooks.TryReportSessionSkipAsync(testCases, sink, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            await _engine.RunAsync(testCases, sink, cancellationToken).ConfigureAwait(false);
        }
        catch (MissingDependencyException ex)
        {
            foreach (var test in ex.Tests)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (ex.Errors.TryGetValue(test.Id, out var error))
                {
                    await sink.ReportErrorAsync(test, new InvalidOperationException(error)).ConfigureAwait(false);
                }
                else
                {
                    await sink.ReportSkippedAsync(test.WithSkipReason("Selection has missing dependencies")).ConfigureAwait(false);
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
        }

        _batch?.FinishRun(cancellationToken);
    }

    internal sealed class MessageBusSink(
        IMessageBus messageBus, SessionUid sessionUid, NextUnitFramework producer, bool includeTrx)
        : TestResultSink(includeClassName: includeTrx)
    {
        protected override async Task PublishSharedAsync(SharedTestResult result)
        {
            await PublishAsync(TestNodeFactory.CreateShared(result)).ConfigureAwait(false);
            producer._report?.Record(result);
            RecordBatch(result);
        }

        protected override async Task PublishDetailedAsync(
            SharedTestResult result, TestCaseDescriptor test, TestResultDetails details, Exception? error)
        {
            var reported = error is null ? null : Diagnostics.ForReporting(error);
            var message = reported is null ? test.SkipReason : Diagnostics.Message(reported);
            var properties = new List<IProperty> { TestNodeFactory.CreateState(result, reported, message) };
            if (TestNodeFactory.Timing(result) is { } timing)
            {
                properties.Add(timing);
            }

            if (details.Output is { Length: > 0 } output)
            {
                properties.Add(new StandardOutputProperty(output));
                if (result.ClassName is not null)
                {
                    properties.Add(new TrxMessagesProperty([new StandardOutputTrxMessage(output)]));
                }

                properties.Add(new TestMetadataProperty("TestOutput", output));
            }

            AddArtifactProperties(properties, details.Artifacts);
            var node = TestNodeFactory.CreateDetailed(test, properties, result.ClassName);
            await PublishAsync(node).ConfigureAwait(false);
            producer._report?.RecordDetailed(result, reported?.GetType().FullName, message, test.MethodMetadata);
            RecordBatch(result);
        }

        private Task PublishAsync(TestNode node) =>
            messageBus.PublishAsync(producer, new TestNodeUpdateMessage(sessionUid, node));

        private void RecordBatch(in SharedTestResult result)
        {
            if (result.Outcome != TestOutcome.Skipped)
            {
                producer._batch?.RecordResult(result.Identity.Uid);
            }
        }

        private static void AddArtifactProperties(List<IProperty> properties, IReadOnlyList<Artifact>? artifacts)
        {
            if (artifacts is null || artifacts.Count == 0)
            {
                return;
            }

            // Keep the indexed metadata for consumers of earlier NextUnit versions.
            for (var i = 0; i < artifacts.Count; i++)
            {
                var artifact = artifacts[i];
                if (File.Exists(artifact.FilePath))
                {
                    var file = new FileInfo(artifact.FilePath);
                    properties.Add(new FileArtifactProperty(file, file.Name, artifact.Description));
                }

                properties.Add(new TestMetadataProperty($"Artifact[{i}].FilePath", artifact.FilePath));
                if (artifact.MimeType is not null)
                {
                    properties.Add(new TestMetadataProperty($"Artifact[{i}].MimeType", artifact.MimeType));
                }
                if (artifact.Description is not null)
                {
                    properties.Add(new TestMetadataProperty($"Artifact[{i}].Description", artifact.Description));
                }
            }
        }
    }
}
