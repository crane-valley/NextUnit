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

/// <summary>
/// Represents the NextUnit test framework implementation for Microsoft.Testing.Platform.
/// </summary>
/// <remarks>
/// This class integrates the NextUnit testing framework with the Microsoft.Testing.Platform infrastructure,
/// providing test discovery and execution capabilities.
/// </remarks>
internal sealed class NextUnitFramework :
    ITestFramework,
    IDataProducer,
    IDisposable
{
    private readonly bool _listJson;
    private readonly TestExecutionEngine _engine = new();

    // One framework instance serves every request the platform issues, and discovery and execution
    // requests may overlap, so the one-time initialization below has to be guarded rather than relying
    // on a single caller. The memoized value is the build *task*, not the finished list: expanding a
    // data source can now await an asynchronous member, and nothing may be awaited while a lock is
    // held. The gate also protects session lifecycle registration and the single CLI selection,
    // which must never be published as the full discovery result.
    private readonly Lock _testCasesGate = new();
    // The build is shared by every request, so it cannot borrow any single request's token; each
    // generation carries its own token source and its own waiter count, which is what lets an
    // unfinished build be cancelled once its last waiter leaves without disturbing the others.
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

    /// <summary>
    /// Initializes a new instance of the <see cref="NextUnitFramework"/> class.
    /// </summary>
    /// <param name="capabilities">The test framework capabilities.</param>
    /// <param name="services">The service provider for dependency injection.</param>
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

        // Validate an explicit CLI selection before session setup. Listing and hosts
        // that only send request-local UID filters do not supply this run-wide guard.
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

    /// <summary>
    /// Gets the unique identifier for the NextUnit framework.
    /// </summary>
    public string Uid => "NextUnit.Framework";

    /// <summary>
    /// Gets the version of the NextUnit framework, taken from the assembly informational version.
    /// </summary>
    public string Version => PlatformVersion.Value;

    /// <summary>
    /// Gets the display name of the NextUnit framework.
    /// </summary>
    public string DisplayName => "NextUnit";

    /// <summary>
    /// Gets the description of the NextUnit framework.
    /// </summary>
    public string Description => "Next-gen .NET 10 test framework built on Microsoft.Testing.Platform";

    /// <summary>
    /// Determines whether the framework is enabled.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation. The task result contains <c>true</c> if the framework is enabled; otherwise, <c>false</c>.</returns>
    public Task<bool> IsEnabledAsync() => Task.FromResult(true);

    /// <summary>
    /// Gets the types of data produced by this framework.
    /// </summary>
    public Type[] DataTypesProduced =>
    [
        typeof(TestNodeUpdateMessage)
    ];

    /// <summary>
    /// Creates a new test session.
    /// </summary>
    /// <param name="context">The context for creating the test session.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the result of the test session creation.</returns>
    /// <remarks>
    /// One framework instance serves one session. Microsoft.Testing.Platform builds a framework per
    /// session, so a host that opens a second session on this instance is reusing what it should have
    /// rebuilt, and <see cref="SessionLifecycleRunner"/> refuses it rather than serving it with the
    /// first session's setup state and already-disposed shared instances.
    /// </remarks>
    public Task<CreateTestSessionResult> CreateTestSessionAsync(CreateTestSessionContext context) =>
        CreateTestSessionAsync(context.CancellationToken);

    /// <summary>
    /// Opens the session behind <see cref="CreateTestSessionAsync(CreateTestSessionContext)"/>.
    /// </summary>
    /// <remarks>
    /// Takes the token rather than the context because <see cref="CreateTestSessionContext"/> has no
    /// public constructor, so a test can only reach this through a signature that does not require
    /// one; <see cref="DiscoverAsync"/> is split the same way for the same reason.
    /// </remarks>
    internal async Task<CreateTestSessionResult> CreateTestSessionAsync(CancellationToken cancellationToken)
    {
        // Ahead of the test cases, because a session whose filter matches nothing returns below
        // without ever reaching session setup: checking there would let an empty second session open
        // and only refuse it at the close that follows.
        _sessionHooks.ThrowIfSessionClosed();
        cancellationToken.ThrowIfCancellationRequested();

        // The host can still send a request after a failed create. Do not re-enumerate
        // a failed source in that request or run tests against a partial registry.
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
            // Returning without running session setup is what makes the close skip the
            // [After(Session)] hooks: SessionLifecycleRunner pairs the two phases on whether setup was
            // entered, so a filter that selects nothing runs neither half rather than only the second.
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

    /// <summary>
    /// Executes a test request, either for discovery or execution.
    /// </summary>
    /// <param name="context">The context for executing the request, containing the request type and communication channels.</param>
    /// <returns>A task that represents the asynchronous execution operation.</returns>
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

    /// <summary>
    /// Closes the current test session and performs cleanup.
    /// </summary>
    /// <param name="context">The context for closing the test session.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the result of the test session closure.</returns>
    public Task<CloseTestSessionResult> CloseTestSessionAsync(CloseTestSessionContext context) =>
        CloseTestSessionAsync(context.CancellationToken);

    /// <summary>
    /// Closes the session behind <see cref="CloseTestSessionAsync(CloseTestSessionContext)"/>.
    /// </summary>
    /// <remarks>
    /// Split from the callback for the same reason as
    /// <see cref="CreateTestSessionAsync(CancellationToken)"/>: <see cref="CloseTestSessionContext"/>
    /// has no public constructor, so a test cannot close a session through the callback itself.
    /// </remarks>
    internal async Task<CloseTestSessionResult> CloseTestSessionAsync(CancellationToken cancellationToken)
    {
        // Execute session teardown methods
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

    /// <summary>
    /// Returns the memoized test case list, building it on the first call.
    /// </summary>
    /// <remarks>
    /// The build task is shared, so the data source members run once per successful build however many
    /// requests the platform issues. It runs on its own token rather than any single request's, and
    /// each caller cancels only its own wait, so one cancelled request cannot abort another that is
    /// merely awaiting the same result. A failed build is retried unless it failed after a single
    /// CLI selection opened the session, when the failure must stop the whole session.
    /// <para>
    /// Waiters are counted per build, not globally. When the last waiter walks away from a build
    /// that is still running, nothing will ever observe it, so it is cancelled and dropped instead
    /// of being left cached where every later request would inherit the same stuck work and
    /// whatever resources its data source is holding. The count lives on the build because a
    /// detached generation keeps its own waiters: a shared counter would let a replacement inherit
    /// them and mistake itself for a build that still has an audience. An abandoned reader may
    /// never return, so a replacement uses a separate store and can overlap it. Sources requiring
    /// exclusive external access must coordinate across these independent lifetimes.
    /// </para>
    /// </remarks>
    private async Task<IReadOnlyList<TestCaseDescriptor>> GetTestCasesAsync(CancellationToken cancellationToken) =>
        (await GetOrBuildCasesAsync(usePreparedRun: false, cancellationToken).ConfigureAwait(false)).Cases;

    // Keep the failure that limited this request to the prepared cases. A concurrent setup
    // retry must never turn that partial selection into an executable full run.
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
                // Decide whether to wait, reuse the selection or join full discovery atomically.
                // No provider or test may race the hooks that prepare this session.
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
            // Each caller cancels only its own wait. Binding the build to whichever request happened
            // to start it would let a cancelled discovery abort an unrelated run that is merely
            // awaiting the same result.
            var result = await build.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return new CaseSelection(result, _sessionHooks.SetupFailure);
        }
        // Closing the framework cancels the build itself, even if its waiters are still active.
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
        // A build can fail after the caller that started it has already walked away, leaving a
        // faulted task nobody observed. A late failure belongs to the whole prepared session,
        // so racing requests must observe that same failure instead of retrying its providers.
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
            // Queue even the synchronous prefix. Providers must never execute under this gate.
            _currentBuild = new TestCaseBuild(cancellation, store, Task.Run(async () =>
            {
                // Retire failed sources before reopening exclusive resources. Each waiter can
                // still leave independently while provider cleanup is in progress.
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

    /// <summary>
    /// Records that one waiter has left, cancelling the build if it was the last one.
    /// </summary>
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
                    // The cached result no longer needs the token. Detached providers hold
                    // separate references until they finish.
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

        // Start cancellation outside the gate shared by all discovery requests.
        if (abandoned is not null)
        {
            Abandon(build, abandoned);
        }
    }

    /// <summary>
    /// One generation of the shared test case build: its task, its token source, and the number of
    /// requests currently awaiting it.
    /// </summary>
    /// <remarks>
    /// Grouped into one object so the three can never drift apart. A detached generation stays
    /// reachable through the waiters still holding it, which is exactly why the count cannot live
    /// on the framework.
    /// </remarks>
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

        /// <summary>
        /// Gets or sets the number of requests currently awaiting this build. Guarded by the gate.
        /// </summary>
        public int Waiters { get; set; }

        /// <summary>
        /// Claims the token source for cancellation, returning it to exactly one caller.
        /// </summary>
        /// <remarks>
        /// The last waiter and <see cref="Dispose"/> can both decide to end the same build. Handing
        /// the source out once means the loser cancels nothing rather than operating on a source the
        /// winner has already disposed.
        /// </remarks>
        public DiscoveryCancellation? TakeCancellation()
        {
            var cancellation = _cancellation;
            _cancellation = null;
            return cancellation;
        }
    }

    /// <summary>
    /// Reports whether a failure from cancellation is one that must never be suppressed.
    /// </summary>
    /// <remarks>
    /// <see cref="CancellationTokenSource.Cancel()"/> wraps callback failures in an
    /// <see cref="AggregateException"/>, which is itself never critical, so testing only the outer
    /// exception would swallow an <see cref="OutOfMemoryException"/> thrown by a data source's own
    /// cancellation callback. Every cleanup path in the framework needs that same classification, so
    /// it lives in <see cref="ExceptionHelper"/> and this is the local name for it.
    /// </remarks>
    private static bool IsCriticalFailure(Exception exception) =>
        ExceptionHelper.IsCriticalFailure(exception);

    private static void Abandon(TestCaseBuild build, DiscoveryCancellation? cancellation)
    {
        // CancelAsync marks the token immediately. Its callbacks and the build can
        // finish independently of the request that stopped waiting.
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

        // An interrupted host can dispose the framework without closing the session.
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

    // Guarded by _testCasesGate. The lifecycle gate permits overlapping opens and retries.
    // A canceled attempt releases waiters without authorizing a run before a successful retry.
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
            || !_filterConfig.ShouldIncludeTest(test.Categories, test.Tags, test.DisplayName, test.IsExplicit))
        {
            return null;
        }

        lock (_testCasesGate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(_disposed, this);
            // A concurrent discovery takes precedence, including its failures and cleanup.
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

        // [TestData] members may be asynchronous, so this expansion is awaited with the request's
        // token instead of going through the synchronous AddFilteredExpansion helper.
        var testDataDescriptors = SelectDescriptorsToExpand(
            generatedRegistry.TestDataDescriptors,
            td => !td.DeferredEnumeration && CanProvide(td.BaseId, td, TestSelection.CanProvide) &&
                _filterConfig.ShouldExpandDynamicTest(td.Categories, td.Tags, td.DisplayName, td.IsExplicit));
        if (testDataDescriptors.Count > 0)
        {
            await TestDataExpander.AppendAsync(
                allTestCases, testDataDescriptors, cancellationToken, generatedRegistry.MaxTestCasesPerMethod, replayRows).ConfigureAwait(false);
        }

        // A deferred source is filtered as one unit, by the test method's own name, categories, and
        // tags, and never expanded here. ShouldExpandDynamicTest is deliberately not used: it admits
        // every descriptor as soon as any include filter exists, precisely so row-level metadata can
        // decide afterwards, and there is no row-level metadata to decide with until execution.
        // Letting a filter expand the source anyway would silently restore the startup cost the user
        // opted out of, exactly when they were trying to narrow the run.
        var deferredDescriptors = SelectDescriptorsToExpand(
            generatedRegistry.TestDataDescriptors,
            td => td.DeferredEnumeration && CanProvide(td.BaseId, td, TestSelection.CanProvide) &&
                _filterConfig.ShouldIncludeTest(td.Categories, td.Tags, td.DisplayName, td.IsExplicit));

        AddFilteredExpansion(
            generatedRegistry.ClassDataSourceDescriptors,
            cd => CanProvide(cd.BaseId, cd, TestSelection.CanProvide) &&
                _filterConfig.ShouldExpandDynamicTest(cd.Categories, cd.Tags, cd.DisplayName, cd.IsExplicit),
            descriptors => ClassDataSourceExpander.Expand(descriptors, generatedRegistry.MaxTestCasesPerMethod, store, replayRows),
            allTestCases);

        AddFilteredExpansion(
            generatedRegistry.CombinedDataSourceDescriptors,
            cd => CanProvide(cd.BaseId, cd, TestSelection.CanProvide) &&
                _filterConfig.ShouldExpandDynamicTest(cd.Categories, cd.Tags, cd.DisplayName, cd.IsExplicit),
            descriptors => CombinedDataSourceExpander.Expand(descriptors, generatedRegistry.MaxTestCasesPerMethod, store),
            allTestCases);

        // Filter the private list in place before publishing the discovery cache.
        allTestCases.RemoveAll(tc => !_filterConfig.ShouldIncludeTest(tc.Categories, tc.Tags, tc.DisplayName, tc.IsExplicit));
        if (allTestCases.Count < allTestCases.Capacity / 2)
        {
            allTestCases.TrimExcess();
        }

        // Appended after the row-level pass, not before it: a placeholder was already accepted or
        // rejected as a descriptor above, and its display name names the source rather than any row,
        // so running it through a name filter a second time would reject groups the first pass just
        // admitted.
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
        // A name filter can observe earlier calls to a stateful formatter or time out on a non-target.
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

    /// <summary>
    /// Filters descriptors before expanding them, so data providers are never executed for tests the
    /// current filter excludes, and appends the expansion result.
    /// </summary>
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

    /// <summary>
    /// Publishes one node per discovered test case.
    /// </summary>
    /// <remarks>
    /// Takes the session uid rather than the request because <see cref="TestSessionContext"/> has no
    /// public constructor, so a test can only reach this loop through a signature that does not
    /// require one.
    /// </remarks>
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
            // Microsoft.Testing.Platform counts a node as discovered only when it carries
            // DiscoveredTestNodeStateProperty. Without it a discovery-only request reports an empty
            // assembly and exits with code 8, however many nodes were published, so every consumer
            // that lists before running -- --list-tests, and any IDE that discovers through the
            // platform -- sees no tests at all.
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

        _selectionList?.Record(testCases);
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

        // The cached discovery set serves multiple requests, each with its own selection.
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
        // A prepared selection can still be waiting for setup or a retry when the request arrives.
        // Record its setup failure only when execution observes that outcome.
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
            // ObserveAsync publishes a partial report as soon as this request unwinds.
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

        // A session setup hook that requested a skip disqualifies every test in the session, so the
        // reason is reported per test instead of the tests running.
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

    private sealed class MessageBusSink : ITestExecutionSink
    {
        private readonly IMessageBus _messageBus;
        private readonly SessionUid _sessionUid;
        private readonly NextUnitFramework _producer;
        private readonly bool _includeTrx;

        public MessageBusSink(IMessageBus messageBus, SessionUid sessionUid, NextUnitFramework producer, bool includeTrx)
        {
            _messageBus = messageBus;
            _sessionUid = sessionUid;
            _producer = producer;
            _includeTrx = includeTrx;
        }

        public Task ReportPassedAsync(TestCaseDescriptor test, TestResultDetails details = default) =>
            PublishStateAsync(test, PassedTestNodeStateProperty.CachedInstance, details);

        public Task ReportFailedAsync(TestCaseDescriptor test, AssertionFailedException ex, TestResultDetails details = default)
        {
            var error = Diagnostics.ForReporting(ex);
            var message = Diagnostics.Message(error);
            return PublishStateAsync(test, new FailedTestNodeStateProperty(error, FailureDescription(test, message)), details, message);
        }

        public Task ReportErrorAsync(TestCaseDescriptor test, Exception ex, TestResultDetails details = default)
        {
            var error = Diagnostics.ForReporting(ex);
            var message = Diagnostics.Message(error);
            return PublishStateAsync(test, new ErrorTestNodeStateProperty(error, FailureDescription(test, message)), details, message);
        }

        private static string FailureDescription(TestCaseDescriptor test, string message)
        {
            var uid = test.DeferredGroupUid ?? test.Id.Value;
            var kind = TestSelection.Kind(test);
            if (kind == SelectionKind.Unavailable)
            {
                return message;
            }

            if (kind == SelectionKind.Position)
            {
                message += Environment.NewLine + TestSelection.PositionAdvice;
            }

            var label = test.DeferredGroupUid is null ? "Test UID" : "Deferred group UID (all rows)";
            return $"{message}{Environment.NewLine}{label}: {uid}";
        }

        public Task ReportSkippedAsync(TestCaseDescriptor test, TestResultDetails details = default) =>
            PublishStateAsync(
                test,
                new SkippedTestNodeStateProperty(DiagnosticPolicy.Shared ? DiagnosticPolicy.Omitted : test.SkipReason ?? "Test was skipped"),
                details);

        /// <summary>
        /// Publishes one test node state to the platform message bus.
        /// </summary>
        /// <remarks>
        /// The state property must come first in the list: Microsoft.Testing.Platform reads the
        /// outcome from the first state property it finds on the node.
        /// </remarks>
        private async Task PublishStateAsync(
            TestCaseDescriptor test,
            IProperty state,
            TestResultDetails details,
            string? message = null)
        {
            var properties = new List<IProperty> { state };
            if (details.WasExecuted)
            {
                properties.Add(new TimingProperty(new TimingInfo(details.StartTime, details.EndTime, details.Duration)));
            }

            if (details.Output is { Length: > 0 } output)
            {
                properties.Add(new StandardOutputProperty(output));
                if (_includeTrx)
                {
                    properties.Add(new TrxMessagesProperty([new StandardOutputTrxMessage(output)]));
                }

                properties.Add(new TestMetadataProperty("TestOutput", output));
            }

            AddArtifactProperties(properties, details.Artifacts);

            var testNode = TestNodeFactory.CreateWithOwnedProperties(test, properties, _includeTrx);

            await _messageBus.PublishAsync(
                _producer,
                new TestNodeUpdateMessage(
                    _sessionUid,
                    testNode)).ConfigureAwait(false);
            _producer._report?.Record(test, state, details, message);
            if (state is not SkippedTestNodeStateProperty)
            {
                _producer._batch?.RecordResult(test.Id.Value);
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
                // AttachArtifact normalizes existing files, but teardown may have deleted one.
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
