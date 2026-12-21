using Microsoft.Testing.Extensions.TrxReport.Abstractions;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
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
    // TODO M4: _services will be used for dependency injection and service resolution
#pragma warning disable IDE0052 // Remove unread private members
    private readonly IServiceProvider _services;
#pragma warning restore IDE0052
    private readonly TestExecutionEngine _engine = new();

    // One framework instance serves every request the platform issues, and discovery and execution
    // requests may overlap, so the one-time initialization below has to be guarded rather than relying
    // on a single caller. The memoized value is the build *task*, not the finished list: expanding a
    // data source can now await an asynchronous member, and nothing may be awaited while a lock is
    // held. _testCasesGate covers both _testCasesTask and _assemblyLifecycleInitialized because they
    // are published together by the same one-time build in GetTestCasesAsync.
    private readonly Lock _testCasesGate = new();
    // The build is shared by every request, so it cannot borrow any single request's token; each
    // generation carries its own token source and its own waiter count, which is what lets an
    // unfinished build be cancelled once its last waiter leaves without disturbing the others.
    private TestCaseBuild? _currentBuild;
    private readonly TestFilterConfiguration _filterConfig;
    private readonly NextUnitTrxCapability? _trx;

    private readonly SessionLifecycleRunner _sessionHooks = new();
    private volatile string? _discoveryError;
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
        _services = services;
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

        // The host can still send a request after a failed create. Do not re-enumerate
        // a failed source in that request or run tests against a partial registry.
        if (_discoveryError is not null)
        {
            return new CreateTestSessionResult { IsSuccess = false, ErrorMessage = _discoveryError };
        }

        IReadOnlyList<TestCaseDescriptor> testCases;
        try
        {
            testCases = await GetTestCasesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!IsCriticalFailure(ex) &&
            !(ex is OperationCanceledException canceled && RunCancellationClassifier.IsRunCancellation(canceled, cancellationToken)))
        {
            var failure = RunCancellationClassifier.ToFailure(ex,
                "Test discovery threw OperationCanceledException that does not represent run cancellation.");
            _discoveryError = $"Test discovery failed: {failure}";
            return new CreateTestSessionResult { IsSuccess = false, ErrorMessage = _discoveryError };
        }

        if (testCases.Count == 0)
        {
            // Returning without running session setup is what makes the close skip the
            // [After(Session)] hooks: SessionLifecycleRunner pairs the two phases on whether setup was
            // entered, so a filter that selects nothing runs neither half rather than only the second.
            return new CreateTestSessionResult { IsSuccess = true };
        }

        // Session lifecycle methods are now collected globally via GetTestCases
        var error = await _sessionHooks.RunSetupOnceAsync(cancellationToken).ConfigureAwait(false);

        return error is null
            ? new CreateTestSessionResult { IsSuccess = true }
            : new CreateTestSessionResult { IsSuccess = false, ErrorMessage = error };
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
        var error = await _sessionHooks.RunTeardownAsync(cancellationToken).ConfigureAwait(false);

        return error is null
            ? new CloseTestSessionResult { IsSuccess = true }
            : new CloseTestSessionResult { IsSuccess = false, ErrorMessage = error };
    }

    /// <summary>
    /// Returns the memoized test case list, building it on the first call.
    /// </summary>
    /// <remarks>
    /// The build task is shared, so the data source members run once per process however many
    /// requests the platform issues. It runs on its own token rather than any single request's, and
    /// each caller cancels only its own wait, so one cancelled request cannot abort another that is
    /// merely awaiting the same result. A build that ends in failure is dropped rather than
    /// memoized, so the next request rebuilds instead of replaying the failure.
    /// <para>
    /// Waiters are counted per build, not globally. When the last waiter walks away from a build
    /// that is still running, nothing will ever observe it, so it is cancelled and dropped instead
    /// of being left cached where every later request would inherit the same stuck work and
    /// whatever resources its data source is holding. The count lives on the build because a
    /// detached generation keeps its own waiters: a shared counter would let a replacement inherit
    /// them and mistake itself for a build that still has an audience.
    /// </para>
    /// </remarks>
    private async Task<IReadOnlyList<TestCaseDescriptor>> GetTestCasesAsync(CancellationToken cancellationToken)
    {
        TestCaseBuild build;

        lock (_testCasesGate)
        {
            // Starting a build after disposal would hand the data sources an already-cancelled
            // token; failing here instead names the object the caller actually misused.
            ObjectDisposedException.ThrowIf(_disposed, this);

            // A build can fail after the caller that started it has already walked away, leaving a
            // faulted task nobody observed. Dropping it on acquisition means the next request
            // rebuilds, rather than being handed a failure that belonged to someone else.
            if (_currentBuild is { Task: { IsCompleted: true, IsCompletedSuccessfully: false } })
            {
                _currentBuild = null;
            }

            if (_currentBuild is null)
            {
                var cancellation = new CancellationTokenSource();

                // BuildTestCasesAsync runs synchronously up to its first await, so the synchronous
                // data sources are still expanded under the gate exactly as they were before.
                _currentBuild = new TestCaseBuild(cancellation, StartBuild(cancellation.Token));
            }

            build = _currentBuild;
            build.Waiters++;
        }

        try
        {
            // Each caller cancels only its own wait. Binding the build to whichever request happened
            // to start it would let a cancelled discovery abort an unrelated run that is merely
            // awaiting the same result.
            return await build.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ReleaseBuild(build);
        }
    }

    /// <summary>
    /// Records that one waiter has left, cancelling the build if it was the last one.
    /// </summary>
    private void ReleaseBuild(TestCaseBuild build)
    {
        CancellationTokenSource? abandoned = null;
        CancellationTokenSource? finished = null;

        lock (_testCasesGate)
        {
            if (--build.Waiters == 0)
            {
                var cancellation = build.TakeCancellation();

                if (build.Task.IsCompleted)
                {
                    // A finished build keeps serving its cached result, but nothing will read its
                    // token again. Releasing the source here stops a data source's registrations and
                    // callback closures from staying rooted for the framework's whole lifetime.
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

        // Cancelled outside the gate: Cancel runs its registered callbacks inline, and running
        // arbitrary continuation work while holding the lock every request needs is how a
        // discovery-time stall turns into a deadlock.
        CancelAndDispose(abandoned);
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
        private CancellationTokenSource? _cancellation;

        public TestCaseBuild(CancellationTokenSource cancellation, Task<IReadOnlyList<TestCaseDescriptor>> task)
        {
            _cancellation = cancellation;
            Task = task;
        }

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
        public CancellationTokenSource? TakeCancellation()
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

    private static void CancelAndDispose(CancellationTokenSource? cancellation)
    {
        if (cancellation is null)
        {
            return;
        }

        // The using is load-bearing, not decoration: Cancel runs registered callbacks inline, and one
        // that throws must not leave the source undisposed.
        using (cancellation)
        {
            try
            {
                cancellation.Cancel();
            }
            catch (Exception ex) when (!IsCriticalFailure(ex))
            {
                // This runs from a finally block and from Dispose. A data source is free to register
                // its own callback on the token it was handed, and letting one that throws escape
                // here would replace whatever exception was already propagating with an unrelated
                // cleanup failure -- the original cause of the run failing would simply vanish.
                // Nothing downstream can act on it either: the build is already being abandoned.
            }
        }
    }

    /// <summary>
    /// Cancels and releases the shared build.
    /// </summary>
    /// <remarks>
    /// The build no longer belongs to any single request, so disposal is where its lifetime ends:
    /// once the framework is gone, nothing can still want the result. A host that never disposes the
    /// framework loses nothing but the early cancellation, because the build dies with the process
    /// and every caller already cancels its own wait independently.
    /// <para>
    /// This is also the backstop for the shared data source instances. Session teardown releases them
    /// on the normal path, but the platform closes a session only after the request completed, so a
    /// cancelled or failed request would otherwise leave whatever they hold alive until the process
    /// exits.
    /// </para>
    /// </remarks>
    public void Dispose()
    {
        CancellationTokenSource? abandoned = null;

        // Idempotent: Cancel() on an already-disposed source throws, and a host is free to dispose
        // an extension more than once.
        lock (_testCasesGate)
        {
            if (!_disposed)
            {
                _disposed = true;
                abandoned = _currentBuild?.TakeCancellation();
                _currentBuild = null;
            }
        }

        CancelAndDispose(abandoned);

        // Deliberately outside the idempotence guard. A data source whose constructor finished after
        // an earlier pass had taken its snapshot is left for the next cleanup by design, and a second
        // Dispose is the only next cleanup it can still get.
        DisposeSharedInstances();
    }

    /// <summary>
    /// Releases any shared data source instance session teardown did not get to.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A no-op on the normal path: <see cref="SessionLifecycleRunner.RunTeardownAsync"/> already
    /// emptied the store, and emptying it again removes nothing. Blocking is acceptable here for the
    /// same reason it is in the VSTest adapter, and unavoidable in a synchronous
    /// <see cref="IDisposable.Dispose"/>.
    /// </para>
    /// <para>
    /// One case is knowingly left alone. A cancelled request can leave a build detached and still
    /// expanding, because a synchronous data source neither observes the token nor is awaited by the
    /// waiter that walked away, so this can release an instance that build is enumerating. Releasing
    /// the resources of a cancelled run is worth that: the detached build's rows are already
    /// discarded, its failure is already swallowed by the continuation in
    /// <see cref="StartBuild"/>, and the alternative is leaking a connection or a container on every
    /// cancelled run. Arbitrating it properly means waiting on user code from
    /// <see cref="IDisposable.Dispose"/>, which is worse than either.
    /// </para>
    /// </remarks>
    private static void DisposeSharedInstances()
    {
        try
        {
            SharedInstanceStore.DisposeAll();
        }
        catch (Exception ex) when (!IsCriticalFailure(ex))
        {
            // Nothing downstream can act on this. Dispose runs while the host is tearing the run
            // down, often with an exception already propagating, and replacing that exception with a
            // cleanup failure would hide why the run ended. Session close reports the same failure
            // properly whenever it gets to run.
        }
    }

    /// <summary>
    /// Starts the shared build and makes sure its failure is observed.
    /// </summary>
    /// <remarks>
    /// Now that a caller can cancel its own wait and leave, a failing build may end up with nobody
    /// awaiting it. Reading the exception here keeps that case out of
    /// <see cref="TaskScheduler.UnobservedTaskException"/>; the failure still propagates normally to
    /// anyone who does await the task.
    /// </remarks>
    private Task<IReadOnlyList<TestCaseDescriptor>> StartBuild(CancellationToken cancellationToken)
    {
        var buildTask = BuildTestCasesAsync(cancellationToken);

        _ = buildTask.ContinueWith(
            static failed => _ = failed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        return buildTask;
    }

    /// <summary>
    /// Builds the filtered test case list.
    /// </summary>
    private async Task<IReadOnlyList<TestCaseDescriptor>> BuildTestCasesAsync(CancellationToken cancellationToken)
    {
        var generatedRegistry = GeneratedTestRegistryStore.Current;
        if (generatedRegistry is null)
        {
            return Array.Empty<TestCaseDescriptor>();
        }

        var allTestCases = new List<TestCaseDescriptor>();

        allTestCases.AddRange(generatedRegistry.TestCases);

        // [TestData] members may be asynchronous, so this expansion is awaited with the request's
        // token instead of going through the synchronous AddFilteredExpansion helper.
        var testDataDescriptors = SelectDescriptorsToExpand(
            generatedRegistry.TestDataDescriptors,
            td => !td.DeferredEnumeration &&
                _filterConfig.ShouldExpandDynamicTest(td.Categories, td.Tags, td.DisplayName, td.IsExplicit));
        if (testDataDescriptors.Count > 0)
        {
            allTestCases.AddRange(
                await TestDataExpander.ExpandAsync(
                    testDataDescriptors,
                    cancellationToken,
                    generatedRegistry.MaxTestCasesPerMethod).ConfigureAwait(false));
        }

        // A deferred source is filtered as one unit, by the test method's own name, categories, and
        // tags, and never expanded here. ShouldExpandDynamicTest is deliberately not used: it admits
        // every descriptor as soon as any include filter exists, precisely so row-level metadata can
        // decide afterwards, and there is no row-level metadata to decide with until execution.
        // Letting a filter expand the source anyway would silently restore the startup cost the user
        // opted out of, exactly when they were trying to narrow the run.
        var deferredDescriptors = SelectDescriptorsToExpand(
            generatedRegistry.TestDataDescriptors,
            td => td.DeferredEnumeration &&
                _filterConfig.ShouldIncludeTest(td.Categories, td.Tags, td.DisplayName, td.IsExplicit));

        AddFilteredExpansion(
            generatedRegistry.ClassDataSourceDescriptors,
            cd => _filterConfig.ShouldExpandDynamicTest(cd.Categories, cd.Tags, cd.DisplayName, cd.IsExplicit),
            descriptors => ClassDataSourceExpander.Expand(descriptors, generatedRegistry.MaxTestCasesPerMethod),
            allTestCases);

        AddFilteredExpansion(
            generatedRegistry.CombinedDataSourceDescriptors,
            cd => _filterConfig.ShouldExpandDynamicTest(cd.Categories, cd.Tags, cd.DisplayName, cd.IsExplicit),
            descriptors => CombinedDataSourceExpander.Expand(descriptors, generatedRegistry.MaxTestCasesPerMethod),
            allTestCases);

        // Apply category and tag filtering to static test cases
        var filteredTestCases = allTestCases.Where(tc => _filterConfig.ShouldIncludeTest(tc.Categories, tc.Tags, tc.DisplayName, tc.IsExplicit)).ToList();

        // Appended after the row-level pass, not before it: a placeholder was already accepted or
        // rejected as a descriptor above, and its display name names the source rather than any row,
        // so running it through a name filter a second time would reject groups the first pass just
        // admitted.
        if (deferredDescriptors.Count > 0)
        {
            filteredTestCases.AddRange(
                await TestDataExpander.ExpandAsync(
                    deferredDescriptors,
                    cancellationToken,
                    generatedRegistry.MaxTestCasesPerMethod).ConfigureAwait(false));
        }

        // Get global lifecycle methods from the registry and set on engine (one-time).
        // A registry with no asynchronous data source completes this method without ever awaiting,
        // so this can run while GetTestCasesAsync still holds the gate. That reentrancy is
        // deliberate and safe: System.Threading.Lock is recursive for the thread that owns it.
        lock (_testCasesGate)
        {
            if (!_assemblyLifecycleInitialized)
            {
                _engine.SetGlobalAssemblyLifecycle(
                    generatedRegistry.GlobalBeforeAssemblyMethods,
                    generatedRegistry.GlobalAfterAssemblyMethods);
                _sessionHooks.AddMethods(
                    generatedRegistry.GlobalBeforeSessionMethods,
                    generatedRegistry.GlobalAfterSessionMethods);

                _assemblyLifecycleInitialized = true;
            }
        }

        return filteredTestCases;
    }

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
        var testCases = await SelectTestCasesAsync(filter, cancellationToken).ConfigureAwait(false);

        foreach (var testCase in testCases)
        {
            // Microsoft.Testing.Platform counts a node as discovered only when it carries
            // DiscoveredTestNodeStateProperty. Without it a discovery-only request reports an empty
            // assembly and exits with code 8, however many nodes were published, so every consumer
            // that lists before running -- --list-tests, and any IDE that discovers through the
            // platform -- sees no tests at all.
            var testNode = TestNodeFactory.CreateWithOwnedProperties(
                testCase,
                [DiscoveredTestNodeStateProperty.CachedInstance],
                includeTrx: _trx?.IsEnabled == true);

            await messageBus.PublishAsync(
                this,
                new TestNodeUpdateMessage(
                    sessionUid,
                    testNode)).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private async Task<IReadOnlyList<TestCaseDescriptor>> SelectTestCasesAsync(
        ITestExecutionFilter? filter, CancellationToken cancellationToken)
    {
        if (_discoveryError is not null)
        {
            return [];
        }

        var cases = await GetTestCasesAsync(cancellationToken).ConfigureAwait(false);
        if (filter is not TestNodeUidListFilter selected)
        {
            return cases;
        }

        // The cached discovery set serves multiple requests, each with its own selection.
        var ids = selected.TestNodeUids.Select(uid => uid.Value).ToHashSet(StringComparer.Ordinal);
        return cases.Where(test => ids.Contains(test.Id.Value)).ToArray();
    }

    internal async Task RunAsync(
        SessionUid sessionUid,
        IMessageBus messageBus,
        CancellationToken cancellationToken,
        ITestExecutionFilter filter)
    {
        var testCases = await SelectTestCasesAsync(filter, cancellationToken).ConfigureAwait(false);
        var sink = new MessageBusSink(messageBus, sessionUid, this, _trx?.IsEnabled == true);
        if (_sessionHooks.SetupFailure is { } failure)
        {
            foreach (var test in testCases)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (test.IsSkipped)
                {
                    await sink.ReportSkippedAsync(test).ConfigureAwait(false);
                }
                else
                {
                    await sink.ReportErrorAsync(test, failure).ConfigureAwait(false);
                }
            }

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
        }
    }

    private sealed class MessageBusSink : ITestExecutionSink
    {
        private readonly IMessageBus _messageBus;
        private readonly SessionUid _sessionUid;
        private readonly IDataProducer _producer;
        private readonly bool _includeTrx;

        public MessageBusSink(IMessageBus messageBus, SessionUid sessionUid, IDataProducer producer, bool includeTrx)
        {
            _messageBus = messageBus;
            _sessionUid = sessionUid;
            _producer = producer;
            _includeTrx = includeTrx;
        }

        public Task ReportPassedAsync(TestCaseDescriptor test, string? output = null, IReadOnlyList<Artifact>? artifacts = null) =>
            PublishStateAsync(test, PassedTestNodeStateProperty.CachedInstance, output, artifacts);

        public Task ReportFailedAsync(TestCaseDescriptor test, AssertionFailedException ex, string? output = null, IReadOnlyList<Artifact>? artifacts = null) =>
            PublishStateAsync(test, new FailedTestNodeStateProperty(ex, ex.Message), output, artifacts);

        public Task ReportErrorAsync(TestCaseDescriptor test, Exception ex, string? output = null, IReadOnlyList<Artifact>? artifacts = null) =>
            PublishStateAsync(test, new ErrorTestNodeStateProperty(ex), output, artifacts);

        public Task ReportSkippedAsync(TestCaseDescriptor test, IReadOnlyList<Artifact>? artifacts = null) =>
            PublishStateAsync(
                test,
                new SkippedTestNodeStateProperty(test.SkipReason ?? "Test was skipped"),
                output: null,
                artifacts);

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
            string? output,
            IReadOnlyList<Artifact>? artifacts)
        {
            var properties = new List<IProperty> { state };

            if (!string.IsNullOrEmpty(output))
            {
                properties.Add(new StandardOutputProperty(output));
                if (_includeTrx)
                {
                    properties.Add(new TrxMessagesProperty([new StandardOutputTrxMessage(output)]));
                }

                properties.Add(new TestMetadataProperty("TestOutput", output));
            }

            AddArtifactProperties(properties, artifacts);

            var testNode = TestNodeFactory.CreateWithOwnedProperties(test, properties, _includeTrx);

            await _messageBus.PublishAsync(
                _producer,
                new TestNodeUpdateMessage(
                    _sessionUid,
                    testNode)).ConfigureAwait(false);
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
                if (artifact.Description is not null)
                {
                    properties.Add(new TestMetadataProperty($"Artifact[{i}].Description", artifact.Description));
                }
            }
        }

    }
}
