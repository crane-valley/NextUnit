using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using NextUnit.Core;

namespace NextUnit.Internal;

/// <summary>
/// Defines a sink for reporting test execution results.
/// </summary>
internal interface ITestExecutionSink
{
    /// <summary>
    /// Reports that a test has passed successfully.
    /// </summary>
    /// <param name="test">The test case that passed.</param>
    /// <param name="output">The test output captured during execution, or null if no output.</param>
    /// <param name="artifacts">The artifacts attached to the test, or null if none.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public Task ReportPassedAsync(TestCaseDescriptor test, string? output = null, IReadOnlyList<Artifact>? artifacts = null);

    /// <summary>
    /// Reports that a test has failed due to an assertion failure.
    /// </summary>
    /// <param name="test">The test case that failed.</param>
    /// <param name="ex">The assertion exception that caused the failure.</param>
    /// <param name="output">The test output captured during execution, or null if no output.</param>
    /// <param name="artifacts">The artifacts attached to the test, or null if none.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public Task ReportFailedAsync(TestCaseDescriptor test, AssertionFailedException ex, string? output = null, IReadOnlyList<Artifact>? artifacts = null);

    /// <summary>
    /// Reports that a test encountered an unexpected error.
    /// </summary>
    /// <param name="test">The test case that encountered an error.</param>
    /// <param name="ex">The exception that was thrown.</param>
    /// <param name="output">The test output captured during execution, or null if no output.</param>
    /// <param name="artifacts">The artifacts attached to the test, or null if none.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public Task ReportErrorAsync(TestCaseDescriptor test, Exception ex, string? output = null, IReadOnlyList<Artifact>? artifacts = null);

    /// <summary>
    /// Reports that a test was skipped.
    /// </summary>
    /// <param name="test">The test case that was skipped.</param>
    /// <param name="artifacts">The artifacts attached to the test before skipping, or null if none.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public Task ReportSkippedAsync(TestCaseDescriptor test, IReadOnlyList<Artifact>? artifacts = null);
}

/// <summary>
/// Orchestrates the execution of test cases with support for dependencies, parallelism, and lifecycle hooks.
/// </summary>
internal sealed class TestExecutionEngine
{
    private static readonly ConditionalWeakTable<Assembly, string> _assemblyNames = new();
    private readonly ConcurrentDictionary<Type, ClassExecutionContext> _classContexts = new();
    private readonly SemaphoreSlim _assemblySetupLock = new(1, 1);

    // Claimed for the whole of RunAsync. Deliberately not _assemblySetupLock: that lock is held only
    // for the brief windows that touch the assembly flags, and holding it for a whole run would make
    // every setup and reset wait on the run it is part of.
    private int _runInProgress;
    private bool _assemblySetupEntered;
    private string? _assemblySkipReason;
    private readonly List<LifecycleMethodDelegate> _assemblyBeforeMethods = new();
    private readonly List<LifecycleMethodDelegate> _assemblyAfterMethods = new();

    /// <summary>
    /// Sets global lifecycle methods for Assembly scope.
    /// These methods are collected globally across all test classes and should be called
    /// before RunAsync to ensure proper Assembly lifecycle execution.
    /// </summary>
    /// <param name="beforeMethods">Methods to run before any test in the assembly.</param>
    /// <param name="afterMethods">Methods to run after all tests in the assembly.</param>
    public void SetGlobalAssemblyLifecycle(
        IReadOnlyList<LifecycleMethodDelegate>? beforeMethods,
        IReadOnlyList<LifecycleMethodDelegate>? afterMethods)
    {
        if (beforeMethods is not null)
        {
            _assemblyBeforeMethods.AddRange(beforeMethods);
        }

        if (afterMethods is not null)
        {
            _assemblyAfterMethods.AddRange(afterMethods);
        }
    }

    /// <summary>
    /// Runs a collection of test cases asynchronously.
    /// </summary>
    /// <param name="testCases">The test cases to execute.</param>
    /// <param name="sink">The sink for reporting test results.</param>
    /// <param name="cancellationToken">A cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>A task that represents the asynchronous execution operation.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when another run is already in progress on this engine instance.
    /// </exception>
    /// <remarks>
    /// One engine supports many sequential runs, but not overlapping ones: assembly setup state is
    /// shared across the instance, so a run starting while another is still executing would see setup
    /// already done and then tear the assembly down a second time. Callers must await a run before
    /// starting the next on the same engine; this is enforced, not merely documented, and an
    /// overlapping call fails fast instead of corrupting the assembly scope of both runs. Parallelism
    /// within a single run is unaffected.
    /// </remarks>
    public async Task RunAsync(
        IEnumerable<TestCaseDescriptor> testCases,
        ITestExecutionSink sink,
        CancellationToken cancellationToken)
    {
        // Claimed before anything else, in particular before enumerating testCases: a claim made after
        // an argument that throws would never reach a release and would strand the engine forever.
        if (Interlocked.CompareExchange(ref _runInProgress, 1, 0) != 0)
        {
            throw new InvalidOperationException(
                "A test run is already in progress on this TestExecutionEngine instance. " +
                "Assembly-scope state is shared across the instance, so runs must not overlap; " +
                "await the previous RunAsync before starting the next, or use a separate engine.");
        }

        try
        {
            await RunCoreAsync(testCases, sink, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Released here rather than in the run body's own finally, so that everything the claim
            // covers - argument enumeration, graph building, the run, and cleanup - is inside it.
            Interlocked.Exchange(ref _runInProgress, 0);
        }
    }

    private async Task RunCoreAsync(
        IEnumerable<TestCaseDescriptor> testCases,
        ITestExecutionSink sink,
        CancellationToken cancellationToken)
    {
        var testCasesList = testCases.ToList();

        // As early in the run as it can be: before the try/finally below and before assembly setup,
        // so a deferred source sees as little of the lifecycle as possible. It cannot see none of
        // it -- under Microsoft.Testing.Platform session setup has already run by the time a run
        // request reaches the engine, whereas an eager source is read while the test list is built,
        // before that -- which is why the ordering is documented as differing between the two modes
        // rather than claimed to match. Being outside the try is safe precisely because nothing has
        // been set up yet: there is no cleanup for an escaping exception to skip.
        var expansion = await ExpandDeferredDataSourcesAsync(testCasesList, sink, cancellationToken).ConfigureAwait(false);
        testCasesList = expansion.Cases;

        // Note: Assembly lifecycle methods should be set via SetGlobalAssemblyLifecycle before calling RunAsync.
        // This ensures global lifecycle methods from all test classes are properly collected.

        var graph = DependencyGraph.Build(testCasesList, expansion.UnsuccessfulMethods);
        var scheduler = new ParallelScheduler(graph);

        // Wrap sink to track outcomes for ProceedOnFailure support
        var trackingSink = new OutcomeTrackingSink(sink, scheduler);

        // Capture the run-body exception rather than letting it propagate directly, so cleanup failures
        // can be surfaced alongside it. Throwing from the finally would overwrite an in-flight exception
        // (including critical ones); merging happens after the finally instead.
        ExceptionDispatchInfo? bodyFailure = null;
        ExceptionDispatchInfo? cleanupCritical = null;
        OperationCanceledException? cleanupCancellation = null;
        var cleanupFailures = new List<Exception>();

        try
        {
            var setupFailure = await ExecuteAssemblySetupAsync(testCasesList, cancellationToken).ConfigureAwait(false);
            if (setupFailure is not null)
            {
                // Only expanded cases remain here. Failed or empty deferred sources already
                // received their terminal result before assembly setup.
                var reported = false;
                foreach (var test in testCasesList)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (test.IsSkipped)
                    {
                        await trackingSink.ReportSkippedAsync(test).ConfigureAwait(false);
                    }
                    else
                    {
                        await ReportFinalExceptionAsync(test, trackingSink, setupFailure, cancellationToken, forceError: true).ConfigureAwait(false);
                        reported = true;
                    }
                }

                if (!reported)
                {
                    await ReportFinalExceptionAsync(CreateAssemblyScopeTest(testCasesList[0], "AssemblySetup"), sink, setupFailure, cancellationToken, forceError: true)
                        .ConfigureAwait(false);
                }
            }
            else
            {
                await foreach (var batch in scheduler.GetExecutionBatchesAsync(cancellationToken).ConfigureAwait(false))
                {
                    await ExecuteBatchAsync(batch, trackingSink, cancellationToken).ConfigureAwait(false);
                }
            }

            // The last (or only) test may ignore the token and complete normally, leaving no further
            // loop iteration to observe cancellation; surface it here so a cancelled run does not pass.
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (Exception ex)
        {
            bodyFailure = ExceptionDispatchInfo.Capture(ex);
        }
        finally
        {
            // Run each cleanup phase under its own guard: a critical exception escaping one phase must
            // not skip the next, nor mask a critical run-body exception (resolved after the finally).
            try
            {
                var (classCancellation, classFailures) = await CleanupClassInstancesAsync(trackingSink, cancellationToken).ConfigureAwait(false);
                cleanupCancellation = classCancellation;
                cleanupFailures.AddRange(classFailures);
            }
            catch (Exception ex)
            {
                cleanupCritical ??= ExceptionDispatchInfo.Capture(ex);
            }

            try
            {
                var (assemblyCancellation, assemblyFailures) = await ExecuteAssemblyTeardownAsync(testCasesList, trackingSink, cancellationToken).ConfigureAwait(false);
                cleanupCancellation ??= assemblyCancellation;
                cleanupFailures.AddRange(assemblyFailures);
            }
            catch (Exception ex)
            {
                cleanupCritical ??= ExceptionDispatchInfo.Capture(ex);
            }

            _classContexts.Clear();

            // Reset even after a teardown failure so a reused engine starts outside assembly scope.
            await ResetAssemblyScopeStateAsync().ConfigureAwait(false);
        }

        // A critical run-body exception (OOM, stack overflow, ...) must propagate alone and unmasked.
        if (bodyFailure is not null && ExceptionHelper.IsCriticalFailure(bodyFailure.SourceException))
        {
            bodyFailure.Throw();
        }

        // The body was non-critical (or absent), so a critical exception escaping cleanup surfaces next.
        cleanupCritical?.Throw();

        // Cancellation may first fire during cleanup itself (e.g. the final teardown hook cancels the
        // token and returns normally). No hook threw, so nothing was recorded and the pre-cleanup check
        // ran too early; synthesize the cancellation so the cancelled run does not complete successfully.
        var bodyIsRunCancellation = bodyFailure?.SourceException is OperationCanceledException bodyOce
            && IsRunCancellation(bodyOce, cancellationToken);
        if (cancellationToken.IsCancellationRequested && cleanupCancellation is null && !bodyIsRunCancellation)
        {
            cleanupCancellation = new OperationCanceledException(cancellationToken);
        }

        ThrowCombinedFailure(bodyFailure?.SourceException, cleanupCancellation, cleanupFailures, cancellationToken);
    }

    private static bool IsRunCancellation(OperationCanceledException exception, CancellationToken cancellationToken) =>
        RunCancellationClassifier.IsRunCancellation(exception, cancellationToken);

    /// <summary>
    /// Replaces every deferred data source placeholder with the rows it stands for.
    /// </summary>
    /// <remarks>
    /// Deferred enumeration is the one runtime expansion that does not happen at discovery, so this
    /// is where it lands: before the dependency graph is built, which means everything downstream --
    /// the graph, the scheduler, retry, reporting -- sees ordinary test cases and needs no knowledge
    /// of deferral at all.
    /// <para>
    /// A source that fails is reported as an error on its own placeholder rather than aborting the
    /// run. There are no rows to attribute the failure to, and one unreachable data source must not
    /// cost the user every other test in the assembly; the eager path can afford to fail discovery
    /// outright because nothing has started running yet, which is no longer true here.
    /// </para>
    /// <para>
    /// A placeholder whose test is already skipped is left as it is. Its rows would all be reported
    /// skipped, so enumerating them would pay the full cost of the source to produce nothing but a
    /// longer list of skips.
    /// </para>
    /// <para>
    /// Every placeholder therefore leaves this method either replaced by rows or reported to the
    /// sink. That is the invariant the deferred path owes the adapters: a node that discovery
    /// advertised must not vanish during the run, because a run missing it would still report
    /// success.
    /// </para>
    /// </remarks>
    private static async ValueTask<(List<TestCaseDescriptor> Cases, HashSet<TestCaseId>? UnsuccessfulMethods)> ExpandDeferredDataSourcesAsync(
        List<TestCaseDescriptor> testCases,
        ITestExecutionSink sink,
        CancellationToken cancellationToken)
    {
        if (!testCases.Any(RequiresDeferredExpansion))
        {
            return (testCases, null);
        }

        var expanded = new List<TestCaseDescriptor>(testCases.Count);
        HashSet<TestCaseId>? unsuccessfulMethods = null;

        foreach (var testCase in testCases)
        {
            if (!RequiresDeferredExpansion(testCase))
            {
                expanded.Add(testCase);
                continue;
            }

            IReadOnlyList<TestCaseDescriptor> rows;

            // The try covers the expansion and nothing else. Reporting from inside it would let a
            // sink failure be caught by the handler below, which would then re-report the same test
            // as a data source error: the sink's own failure would be hidden behind an invented
            // expansion failure that never happened.
            try
            {
                rows = await TestDataExpander
                    .ExpandDeferredAsync(testCase.DeferredDataSource!, cancellationToken)
                    .ConfigureAwait(false);
            }
            // Run cancellation is excluded by the filter rather than caught and rethrown: it is the
            // run ending, not this source failing, and a filter leaves it to propagate without the
            // handler ever running -- which keeps the first-chance debugger behavior intact.
            catch (Exception ex) when (
                !ExceptionHelper.IsCriticalFailure(ex) &&
                !(ex is OperationCanceledException cancellation && IsRunCancellation(cancellation, cancellationToken)))
            {
                await ReportFinalExceptionAsync(testCase, sink, ex, cancellationToken, forceError: true).ConfigureAwait(false);
                (unsuccessfulMethods ??= []).Add(new TestCaseId(testCase.DeferredDataSource!.BaseId));
                continue;
            }

            if (rows.Count == 0)
            {
                // Discovery already advertised this placeholder, so dropping it silently would leave
                // a test the user can see and select but that never reports anything, and a run
                // missing it entirely would still pass. Reported as skipped rather than failed to
                // match the eager path, where a source with no rows produces no tests, not an error.
                await sink.ReportSkippedAsync(
                    testCase.WithSkipReason(
                        $"The deferred data source '{testCase.DeferredDataSource!.DataSourceName}' produced no rows."))
                    .ConfigureAwait(false);
                (unsuccessfulMethods ??= []).Add(new TestCaseId(testCase.DeferredDataSource!.BaseId));
                continue;
            }

            // The rows are copied into the run's single list rather than the expander writing
            // straight into it. That leaves the returned list alive for the length of one copy, and
            // the alternative was considered and rejected: appending in place means a group whose
            // source fails halfway has already contributed rows that would have to be truncated
            // back out, trading a short-lived array of references -- eight bytes per row, against
            // rows that are referenced once and shared -- for a new failure mode on the path where
            // failures are expected. DependencyGraph.Build needs one list either way.
            expanded.AddRange(rows);
        }

        return (expanded, unsuccessfulMethods);
    }

    private static bool RequiresDeferredExpansion(TestCaseDescriptor testCase) =>
        testCase.DeferredDataSource is not null && !testCase.IsSkipped;

    /// <summary>
    /// Surfaces the run-body exception together with any cleanup failures so that neither run
    /// cancellation nor a coexisting teardown/report failure is silently lost.
    /// </summary>
    private static void ThrowCombinedFailure(
        Exception? bodyException,
        OperationCanceledException? cleanupCancellation,
        List<Exception> cleanupFailures,
        CancellationToken cancellationToken)
    {
        // A body OCE counts as run cancellation only when it is genuine run cancellation; an OCE carrying
        // a foreign token (e.g. a setup hook or sink throwing its own) is a normal failure. Represent
        // cancellation once, whether observed by the run body or during cleanup.
        OperationCanceledException? bodyCancellation =
            bodyException is OperationCanceledException oce && IsRunCancellation(oce, cancellationToken)
                ? oce
                : null;
        var cancellation = bodyCancellation ?? cleanupCancellation;

        var failures = new List<Exception>();
        if (bodyException is not null && !ReferenceEquals(bodyException, bodyCancellation))
        {
            // Wrap a non-run OCE so it is not mistaken for run cancellation (which adapters swallow).
            failures.Add(RunCancellationClassifier.ToFailure(
                bodyException,
                "A run operation threw OperationCanceledException that does not represent run cancellation."));
        }

        failures.AddRange(cleanupFailures);

        if (failures.Count == 0)
        {
            // Pure cancellation, or a completely clean run.
            if (cancellation is not null)
            {
                ExceptionDispatchInfo.Capture(cancellation).Throw();
            }

            return;
        }

        if (cancellation is null && failures.Count == 1)
        {
            ExceptionDispatchInfo.Capture(failures[0]).Throw();
            return;
        }

        var all = new List<Exception>(failures.Count + 1);
        if (cancellation is not null)
        {
            all.Add(cancellation);
        }

        all.AddRange(failures);

        throw new AggregateException(
            cancellation is not null
                ? "The test run was cancelled and one or more cleanup steps failed."
                : "One or more cleanup steps failed.",
            all);
    }

    /// <summary>
    /// Executes a batch of tests in parallel with the specified degree of parallelism.
    /// </summary>
    /// <param name="batch">The batch of tests to execute.</param>
    /// <param name="sink">The sink for reporting test results.</param>
    /// <param name="cancellationToken">A cancellation token to observe.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    private async Task ExecuteBatchAsync(
        TestBatch batch,
        ITestExecutionSink sink,
        CancellationToken cancellationToken)
    {
        if (batch.HasUnresolvedDependencies)
        {
            foreach (var test in batch.Tests)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await sink.ReportErrorAsync(test, new InvalidOperationException(
                    $"Unresolved dependency cycle prevents '{test.Id.Value}' from running.")).ConfigureAwait(false);
            }
            return;
        }

        // Handle skip batches - tests skipped due to failed dependencies.
        // These tests have already been marked with skip reasons via WithSkipReason("Dependency failed")
        // in ParallelScheduler.GetExecutionBatchesAsync before being yielded as a skip batch.
        if (batch.IsSkipBatch)
        {
            foreach (var test in batch.Tests)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await sink.ReportSkippedAsync(test).ConfigureAwait(false);
            }
            return;
        }

        if (batch.IsSerial || batch.MaxDegreeOfParallelism == 1)
        {
            // Execute serially
            foreach (var test in batch.Tests)
            {
                // Stop starting new tests once the run is cancelled, even if the previous test
                // ignored the token and returned normally.
                cancellationToken.ThrowIfCancellationRequested();
                await ExecuteSingleAsync(test, sink, cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            // Execute in parallel with limit
            var options = new ParallelOptions
            {
                MaxDegreeOfParallelism = batch.MaxDegreeOfParallelism,
                CancellationToken = cancellationToken
            };

            // Parallel.ForEachAsync can surface just one worker error, or only cancellation.
            // Keep the original faults until every worker has unwound.
            ConcurrentQueue<Exception>? faults = null;
            try
            {
                await Parallel.ForEachAsync(batch.Tests, options, async (test, ct) =>
                {
                    try
                    {
                        await ExecuteSingleAsync(test, sink, ct).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        if (ExceptionHelper.IsCriticalFailure(ex) ||
                            ex is not OperationCanceledException canceled ||
                            !(IsRunCancellation(canceled, ct) || IsRunCancellation(canceled, cancellationToken)))
                        {
                            LazyInitializer.EnsureInitialized(ref faults)!.Enqueue(ex);
                        }
                        throw;
                    }
                }).ConfigureAwait(false);
            }
            catch when (faults is not null)
            {
                if (faults.Count == 1)
                {
                    ExceptionDispatchInfo.Capture(faults.Single()).Throw();
                }
                throw new AggregateException("Parallel test execution failed.", faults);
            }
        }
    }

    /// <summary>
    /// Executes assembly-level setup methods.
    /// </summary>
    private async Task<Exception?> ExecuteAssemblySetupAsync(List<TestCaseDescriptor> testCases, CancellationToken cancellationToken)
    {
        if (testCases.Count == 0)
        {
            return null;
        }

        // Use semaphore to ensure assembly setup runs only once even in parallel execution
        await _assemblySetupLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _assemblySetupEntered = true;

            try
            {
                // Assembly lifecycle methods are always static (enforced by generator),
                // so the instance parameter is unused. We pass null for efficiency.
                foreach (var beforeMethod in _assemblyBeforeMethods)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await ExceptionHelper.ObserveAsync(beforeMethod(null!, cancellationToken)).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                }
            }
            catch (TestSkippedException ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                _assemblySkipReason = ex.Message;
            }
            catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex) &&
                !(ex is OperationCanceledException canceled && IsRunCancellation(canceled, cancellationToken)))
            {
                return RunCancellationClassifier.ToFailure(ex,
                    "Assembly setup threw OperationCanceledException that does not represent run cancellation.");
            }

            return null;
        }
        finally
        {
            _assemblySetupLock.Release();
        }
    }

    /// <summary>
    /// Clears the assembly-scope state that belongs to a single run, so the next run on a reused engine
    /// starts from the same state a fresh engine would have.
    /// </summary>
    /// <remarks>
    /// Taken under the setup lock because that is where the flag is written; the run's own token is not
    /// used, since a cancelled run must still hand a clean engine to the next one.
    /// </remarks>
    private async Task ResetAssemblyScopeStateAsync()
    {
        await _assemblySetupLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            _assemblySetupEntered = false;
            _assemblySkipReason = null;
        }
        finally
        {
            _assemblySetupLock.Release();
        }
    }

    /// <summary>
    /// Executes assembly-level teardown methods.
    /// </summary>
    /// <returns>
    /// The run cancellation observed during teardown (if any) and every sink-reporting failure, so the
    /// caller can surface a teardown failure even when it could not be delivered to the sink.
    /// </returns>
    private async Task<(OperationCanceledException? Cancellation, List<Exception> Failures)> ExecuteAssemblyTeardownAsync(
        List<TestCaseDescriptor> testCases, ITestExecutionSink sink, CancellationToken cancellationToken)
    {
        if (!_assemblySetupEntered || _assemblyAfterMethods.Count == 0 || testCases.Count == 0)
        {
            return (null, new List<Exception>());
        }

        OperationCanceledException? cancellation = null;
        var failures = new List<Exception>();

        // Assembly lifecycle methods are always static (enforced by generator),
        // so the instance parameter is unused. We pass null for efficiency.
        // Catch per hook so a hook observing cancellation (or failing) still runs every remaining hook;
        // the first such failure is returned so the run does not silently complete as successful.
        foreach (var afterMethod in _assemblyAfterMethods)
        {
            try
            {
                await ExceptionHelper.ObserveAsync(afterMethod(null!, cancellationToken)).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!ExceptionHelper.IsCriticalFailure(ex) && IsRunCancellation(ex, cancellationToken))
            {
                // Genuine run cancellation (the OCE carries the run token).
                cancellation ??= ex;
            }
            catch (OperationCanceledException ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                // An OCE carrying a different token (or none) is the hook's own unrelated cancellation.
                // Wrap it in a non-OCE so it is surfaced as a teardown failure rather than being
                // mistaken for run cancellation (which downstream adapters swallow).
                failures.Add(RunCancellationClassifier.ToFailure(
                    ex,
                    "An assembly teardown method threw OperationCanceledException that does not represent run cancellation."));
            }
            catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                failures.Add(ex);
            }
        }

        if (failures.Count == 0)
        {
            return (cancellation, failures);
        }

        // Aggregate all hook failures into a single node so multiple failures do not collide on the
        // same "[AssemblyTeardown]" identity.
        var teardownNode = CreateAssemblyScopeTest(testCases[0], "AssemblyTeardown");
        var error = failures.Count == 1
            ? failures[0]
            : new AggregateException("One or more assembly teardown methods failed.", failures);

        try
        {
            await sink.ReportErrorAsync(teardownNode, error).ConfigureAwait(false);
            return (cancellation, new List<Exception>());
        }
        catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
        {
            Diagnostics.SafeWriteError($"[NextUnit] Failed to report assembly teardown error for '{teardownNode.Id.Value}'", ex);

            // Preserve BOTH the original teardown error and the sink failure; reporting the sink failure
            // alone would silently lose the teardown exception it was carrying.
            return (cancellation, new List<Exception>
            {
                new AggregateException(
                    $"Failed to report assembly teardown error for '{teardownNode.Id.Value}'.", error, ex)
            });
        }
    }

    /// <summary>
    /// Builds a synthetic node describing an assembly-scope failure.
    /// </summary>
    /// <remarks>
    /// Reporting through the sink makes the failure visible as a test result in every adapter, instead
    /// of only surfacing as an exception thrown out of <see cref="RunAsync"/> that adapters cannot
    /// attribute to anything.
    /// </remarks>
    private static TestCaseDescriptor CreateAssemblyScopeTest(
        TestCaseDescriptor representativeTest,
        string scope)
    {
        var assemblyName = _assemblyNames.GetValue(
            representativeTest.TestClass.Assembly,
            static assembly => assembly.GetName().Name ?? "");

        return new TestCaseDescriptor
        {
            Id = new TestCaseId($"{assemblyName}.[{scope}]"),
            DisplayName = $"{assemblyName} ({scope})",
            TestClass = representativeTest.TestClass,
            MethodName = scope
        };
    }

    /// <summary>
    /// Executes a single test case with its lifecycle hooks.
    /// </summary>
    /// <param name="testCase">The test case to execute.</param>
    /// <param name="sink">The sink for reporting the test result.</param>
    /// <param name="cancellationToken">A cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>A task that represents the asynchronous execution operation.</returns>
    private async Task ExecuteSingleAsync(
        TestCaseDescriptor testCase,
        ITestExecutionSink sink,
        CancellationToken cancellationToken)
    {
        // Handle pre-execution skip conditions
        var skipResult = await CheckSkipConditionsAsync(testCase, sink, cancellationToken).ConfigureAwait(false);
        if (skipResult.ShouldReturn)
        {
            return;
        }

        await ExecuteWithRetryAsync(testCase, sink, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks pre-execution skip conditions for a test case.
    /// </summary>
    /// <returns>A result indicating whether the test should be skipped and execution should return.</returns>
    private async Task<SkipCheckResult> CheckSkipConditionsAsync(
        TestCaseDescriptor testCase,
        ITestExecutionSink sink,
        CancellationToken cancellationToken)
    {
        // Check if test is skipped (compile-time)
        if (testCase.IsSkipped)
        {
            await sink.ReportSkippedAsync(testCase).ConfigureAwait(false);
            return SkipCheckResult.Skip;
        }

        // Check if assembly setup requested skip
        if (_assemblySkipReason is not null)
        {
            await sink.ReportSkippedAsync(testCase.WithSkipReason(_assemblySkipReason)).ConfigureAwait(false);
            return SkipCheckResult.Skip;
        }

        if (testCase.TestMethod is null && testCase.TestMethodWithArguments is null)
        {
            await sink.ReportErrorAsync(
                testCase,
                new InvalidOperationException($"Test method delegate is null for test '{testCase.Id.Value}'")).ConfigureAwait(false);
            return SkipCheckResult.Skip;
        }

        // Execute class-level setup if not already done
        await EnsureClassSetupAsync(testCase, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        if (_classContexts.TryGetValue(testCase.TestClass, out var classContext))
        {
            if (classContext.SetupFailure is { } setupFailure)
            {
                // Reported on this test's own node, once per test, rather than on a synthetic class
                // node like [ClassTeardown]: that node exists because a cleanup failure happens after
                // the tests and cannot be attributed to one without retroactively failing a test that
                // already passed, whereas the tests of a class whose setup failed provably did not run
                // and are all nodes the adapter already discovered. Reported failed rather than
                // skipped, so a broken fixture cannot pass as a green run.
                //
                // The setup exception is passed on as it was thrown. A wrapper naming the class was
                // rejected: the VSTest adapter records only the outer Message and StackTrace, so it
                // would replace what broke with prose and the hook's stack trace with the null one an
                // exception that was never thrown carries.
                await ReportFinalExceptionAsync(testCase, sink, setupFailure, cancellationToken, forceError: true).ConfigureAwait(false);
                return SkipCheckResult.Skip;
            }

            // Check if class setup requested skip
            if (classContext.SkipReason is not null)
            {
                await sink.ReportSkippedAsync(testCase.WithSkipReason(classContext.SkipReason)).ConfigureAwait(false);
                return SkipCheckResult.Skip;
            }
        }

        return SkipCheckResult.Continue;
    }

    /// <summary>
    /// Creates a new test context for the specified test case.
    /// </summary>
    private static TestContextCapture CreateTestContext(
        TestCaseDescriptor testCase,
        CancellationToken effectiveToken,
        TestOutputCapture testOutput,
        int retryAttempt)
    {
        return new TestContextCapture(
            testName: testCase.MethodName,
            className: testCase.TestClass.Name,
            assemblyName: _assemblyNames.GetValue(
                testCase.TestClass.Assembly,
                static assembly => assembly.GetName().Name ?? ""),
            fullyQualifiedName: testCase.Id.Value,
            categories: testCase.Categories,
            tags: testCase.Tags,
            arguments: testCase.Arguments is { Length: > 0 } args ? [.. args] : testCase.Arguments,
            timeoutMs: testCase.TimeoutMs,
            repeatIndex: testCase.RepeatIndex,
            retryAttempt: retryAttempt,
            cancellationToken: effectiveToken,
            output: testOutput);
    }

    /// <summary>
    /// Executes a test case with retry logic.
    /// </summary>
    private async Task ExecuteWithRetryAsync(
        TestCaseDescriptor testCase,
        ITestExecutionSink sink,
        CancellationToken cancellationToken)
    {
        // A non-positive count would leave the loop below with nothing to execute and fall through to
        // its invariant throw, reporting an internal error for what is really a bad attempt budget.
        // NU0017 rejects the value at the attribute, but a descriptor built by hand reaches the engine
        // without passing an analyzer, and a suppressed diagnostic does too. Running the test once is
        // the safe reading: a node discovery advertised must not vanish from the run, and the throw at
        // the end of the loop keeps meaning "the engine broke" rather than "the user typed 0".
        var maxAttempts = Math.Max(1, testCase.Retry.Count ?? 1);
        var retryDelayMs = testCase.Retry.DelayMs;

        // Resolved once, before any attempt: whether a culture exists does not change between
        // attempts, and a machine missing it should be reported once rather than retried.
        CultureInfo? declaredCulture;
        CultureInfo? declaredUICulture;
        try
        {
            (declaredCulture, declaredUICulture) = CultureScope.Resolve(testCase.Culture);
        }
        catch (CultureNotFoundException ex)
        {
            await sink.ReportErrorAsync(
                testCase,
                new InvalidOperationException(
                    $"Test '{testCase.Id.Value}' declares culture '{ex.InvalidCultureName}', which is not available on this machine.",
                    ex)).ConfigureAwait(false);
            return;
        }

        // Created on the first decision and reused for the rest of this test, so a policy sees the
        // attempts of one test case as one sequence. Never shared with another test case: the field
        // would then have to be synchronized, and a policy's state would leak across tests.
        IRetryPolicy? policy = null;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            // Entered per attempt rather than around the loop so every attempt starts from the
            // declared culture: an attempt that changed it must not decide what the next one sees.
            // Disposal covers every way an attempt ends - pass, failure, timeout, cancellation, and
            // the early returns below - because the loop body is the using scope.
            using var cultureScope = CultureScope.Enter(declaredCulture, declaredUICulture);

            // A fresh timeout source per attempt makes [Timeout] a per-attempt budget; a single
            // source shared across retries would leave later attempts starting already-cancelled.
            var budget = new AttemptBudget(attempt, maxAttempts, testCase.TimeoutMs);
            using var timeoutCts = testCase.TimeoutMs.HasValue
                ? new CancellationTokenSource(testCase.TimeoutMs.Value)
                : null;
            using var attemptSource = timeoutCts is not null || cancellationToken.CanBeCanceled
                ? new CancellationTokenSource()
                : null;
            var effectiveToken = attemptSource?.Token ?? cancellationToken;

            var testOutput = new TestOutputCapture();
            var testContext = CreateTestContext(testCase, effectiveToken, testOutput, attempt);
            using var contextScope = TestContext.Enter(testContext);

            var attemptResult = await ExecuteSingleAttemptAsync(
                testCase, sink, testContext, attemptSource, timeoutCts, testOutput, budget, cancellationToken).ConfigureAwait(false);

            if (attemptResult.IsTerminal)
            {
                return;
            }

            // If the run was cancelled during this attempt, abort instead of retrying or reporting a
            // spurious error: a normal exception from a cancelled attempt is superseded by cancellation,
            // and later attempts would otherwise start on the already-cancelled token.
            cancellationToken.ThrowIfCancellationRequested();

            // Exception is guaranteed non-null because AttemptResult.Retriable(Exception) requires non-null parameter
            var failure = attemptResult.Exception
                ?? throw new InvalidOperationException("Retriable attempt result must have a non-null exception.");

            // Non-terminal failure - check if we should retry. The policy is asked only when a further
            // attempt actually exists: after the last one the answer cannot change anything, and asking
            // anyway would let a throwing policy turn an ordinary failure into an aggregate.
            if (attempt < maxAttempts)
            {
                var decision = await EvaluateRetryDecisionAsync(
                    testCase.Retry.PolicyFactory,
                    policy,
                    failure,
                    testContext,
                    attempt,
                    maxAttempts,
                    cancellationToken).ConfigureAwait(false);
                policy = decision.Policy;

                // The decision may be asynchronous, so the run can be cancelled while it is awaited.
                // Checked again here for the same reason as after the attempt itself: without it a
                // "yes" would start the next attempt on an already-cancelled token, and a "no" or a
                // policy failure would report a test failure that cancellation has superseded.
                cancellationToken.ThrowIfCancellationRequested();

                if (decision.PolicyFailure is not null)
                {
                    // A policy that failed decided nothing, so retrying would be guessing. Report both,
                    // the test's own failure first so the policy failure cannot mask it.
                    AppendAttemptSummary(testOutput, budget);
                    await ReportFinalExceptionAsync(
                        testCase,
                        sink,
                        new AggregateException(
                            "The test failed and the retry policy threw while deciding whether to retry.",
                            failure,
                            decision.PolicyFailure),
                        cancellationToken,
                        testOutput.GetOutput(),
                        testContext.Artifacts).ConfigureAwait(false);
                    return;
                }

                if (decision.ShouldRetry)
                {
                    // Wait before retry if delay is specified
                    if (retryDelayMs > 0)
                    {
                        await Task.Delay(retryDelayMs, cancellationToken).ConfigureAwait(false);
                    }

                    continue;
                }
            }

            // Attempts are spent, or the policy declined a further one: report the failure.
            AppendAttemptSummary(testOutput, budget);
            await ReportFinalExceptionAsync(
                testCase, sink, failure, cancellationToken, testOutput.GetOutput(), testContext.Artifacts).ConfigureAwait(false);
            return;
        }

        // Reaching this point indicates a violation of the retry logic invariants and should be impossible.
        // Throwing here makes such logic errors immediately visible during development.
        throw new InvalidOperationException("Unreachable code path in ExecuteWithRetryAsync: no terminal attempt result was produced.");
    }

    /// <summary>
    /// Asks the configured <see cref="IRetryPolicy"/> whether the failed attempt should run again.
    /// </summary>
    /// <remarks>
    /// With no policy configured the answer is an unconditional yes, which is what
    /// <see cref="RetryAttribute"/> has always meant: every retriable failure is retried until the
    /// attempt budget is spent.
    /// </remarks>
    private static async Task<RetryDecision> EvaluateRetryDecisionAsync(
        RetryPolicyFactoryDelegate? policyFactory,
        IRetryPolicy? policy,
        Exception failure,
        ITestContext testContext,
        int attempt,
        int maxAttempts,
        CancellationToken cancellationToken)
    {
        if (policyFactory is null)
        {
            return new RetryDecision { ShouldRetry = true };
        }

        try
        {
            policy ??= policyFactory()
                ?? throw new InvalidOperationException("The retry policy factory returned null.");

            var shouldRetry = await policy
                .ShouldRetryAsync(new RetryContext(failure, testContext, attempt, maxAttempts, cancellationToken))
                .ConfigureAwait(false);

            return new RetryDecision { ShouldRetry = shouldRetry, Policy = policy };
        }
        catch (OperationCanceledException ex) when (!ExceptionHelper.IsCriticalFailure(ex) && IsRunCancellation(ex, cancellationToken))
        {
            // The run ending is not the policy failing; let it propagate as cancellation so the
            // adapters treat it the same way they treat a cancelled attempt.
            throw;
        }
        catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
        {
            // An OCE carrying a foreign token lands here on purpose: it is the policy's own
            // cancellation, and reporting it as run cancellation would make adapters swallow it.
            return new RetryDecision { PolicyFailure = ex, Policy = policy };
        }
    }

    /// <summary>
    /// Records how many attempts a retried test consumed, in the output reported with the failure.
    /// </summary>
    /// <remarks>
    /// The test output is the reporting channel because it already reaches both adapters and the
    /// user's console; a dedicated result field would be an adapter-visible change, and a separate
    /// statistics store is exactly what the retry design rules out. Written only when retry is
    /// configured, since "after 1 of 1 attempts" on every ordinary failure is noise, and only for
    /// failures: a pass or a runtime skip did not fail after anything.
    /// </remarks>
    private static void AppendAttemptSummary(TestOutputCapture testOutput, AttemptBudget budget)
    {
        if (budget.MaxAttempts <= 1)
        {
            return;
        }

        testOutput.WriteLine(
            $"[NextUnit] Test failed after {budget.Attempt} of {budget.MaxAttempts} attempts.");
    }

    /// <summary>
    /// Where one attempt sits in the test's attempt budget.
    /// </summary>
    /// <remarks>
    /// Carried into the attempt so that every path that ends a retried test in failure - exhausted
    /// attempts, a policy stop, a policy failure, a timeout, a disposal failure - reports the same
    /// attempt count, rather than only the one path the retry loop itself owns.
    /// </remarks>
    private readonly struct AttemptBudget
    {
        private readonly long _started;
        private readonly int? _timeoutMs;

        public AttemptBudget(int attempt, int maxAttempts, int? timeoutMs)
        {
            Attempt = attempt;
            MaxAttempts = maxAttempts;
            _timeoutMs = timeoutMs;
            _started = timeoutMs.HasValue ? Stopwatch.GetTimestamp() : 0;
        }

        // A blocking test can occupy the last worker and delay the timer callback beyond the deadline.
        public bool Expired(CancellationTokenSource? timer) =>
            _timeoutMs is int ms && ms != Timeout.Infinite && (timer?.IsCancellationRequested == true ||
                Stopwatch.GetElapsedTime(_started) >= TimeSpan.FromMilliseconds(ms));

        public void CheckSetupCancellation(CancellationTokenSource? timer, CancellationToken runToken)
        {
            runToken.ThrowIfCancellationRequested();
            if (Expired(timer))
            {
                throw new TestTimeoutException(_timeoutMs!.Value);
            }
        }

        public int Attempt { get; }
        public int MaxAttempts { get; }
    }

    /// <summary>
    /// The outcome of asking the retry policy about one failed attempt.
    /// </summary>
    private readonly struct RetryDecision
    {
        /// <summary>Whether another attempt should run.</summary>
        public bool ShouldRetry { get; init; }

        /// <summary>The exception the policy threw, or null when it answered.</summary>
        public Exception? PolicyFailure { get; init; }

        /// <summary>
        /// The policy instance, so the caller can reuse it for the remaining decisions of this test.
        /// </summary>
        public IRetryPolicy? Policy { get; init; }
    }

    // A callback completing a test synchronously can resume the attempt on the cancelling
    // thread. Waiting for that registration alone would then return inside the callback.
    // CancelAsync gives us a separate completion task, including any callback failures.
    private sealed class AttemptNotification(CancellationTokenSource source)
    {
        private int _started;
        public Task Completion { get; private set; } = Task.CompletedTask;

        public CancellationTokenRegistration Register(CancellationToken token) =>
            token.UnsafeRegister(static state => ((AttemptNotification)state!).Notify(), this);

        private void Notify()
        {
            if (Interlocked.Exchange(ref _started, 1) == 0)
            {
                Completion = source.CancelAsync();
            }
        }
    }

    /// <summary>
    /// Executes a single test attempt (one iteration of the retry loop).
    /// </summary>
    private async Task<AttemptResult> ExecuteSingleAttemptAsync(
        TestCaseDescriptor testCase,
        ITestExecutionSink sink,
        TestContextCapture currentContext,
        CancellationTokenSource? attemptSource,
        CancellationTokenSource? timeoutCts,
        TestOutputCapture testOutput,
        AttemptBudget budget,
        CancellationToken cancellationToken)
    {
        var notification = attemptSource is null ? null : new AttemptNotification(attemptSource);
        var runRegistration = notification?.Register(cancellationToken) ?? default;
        var timerRegistration = notification?.Register(timeoutCts?.Token ?? default) ?? default;

        object? instance = null;
        var activated = false;
        AttemptResult result = default;
        ExceptionDispatchInfo? critical = null;
        List<Exception>? cleanupFailures = null;
        OperationCanceledException? teardownCancellation = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                instance = TestInstanceActivator.Create(testCase, testOutput, currentContext);
                activated = true; // Static test classes have no instance.
            }
            catch (OperationCanceledException ex) when (!ExceptionHelper.IsCriticalFailure(ex) && cancellationToken.IsCancellationRequested)
            {
                teardownCancellation = new OperationCanceledException(Diagnostics.Message(ex), ex, cancellationToken);
                result = AttemptResult.Reported;
            }
            catch (OperationCanceledException ex) when (!ExceptionHelper.IsCriticalFailure(ex) && budget.Expired(timeoutCts))
            {
                result = AttemptResult.TimedOut(new TestTimeoutException(testCase.TimeoutMs!.Value));
            }
            catch (TestSkippedException ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                result = AttemptResult.Skipped(ex);
            }
            catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                result = AttemptResult.Retriable(ex);
            }

            if (activated)
            {
                var body = await RunAttemptBodyAsync(
                    testCase, instance!, currentContext, currentContext.CancellationToken, timeoutCts, budget, cancellationToken).ConfigureAwait(false);
                result = body.Result;
                cleanupFailures = body.Failures;
                teardownCancellation = body.Cancellation;
            }
        }
        catch (Exception ex) when (ExceptionHelper.IsCriticalFailure(ex))
        {
            critical = ExceptionDispatchInfo.Capture(ex);
        }
        finally
        {
            var cancelledBeforeCleanup = cancellationToken.IsCancellationRequested;
            try
            {
                if (notification is not null)
                {
                    await timerRegistration.DisposeAsync().ConfigureAwait(false);
                    await runRegistration.DisposeAsync().ConfigureAwait(false);
                    await notification.Completion.ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                (cleanupFailures ??= []).Add(ex);
            }
            catch (Exception ex)
            {
                CaptureCritical(ref critical, ex);
            }
            finally
            {
                if (instance is not null)
                {
                    try
                    {
                        currentContext.BeginDisposal(cancellationToken);
                        await DisposeInstanceAsync(instance).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException ex) when (
                        !ExceptionHelper.IsCriticalFailure(ex) && IsRunCancellation(ex, cancellationToken))
                    {
                        teardownCancellation ??= ex;
                    }
                    catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
                    {
                        (cleanupFailures ??= []).Add(ex);
                    }
                    catch (Exception ex)
                    {
                        CaptureCritical(ref critical, ex);
                    }
                }
            }

            if (!cancelledBeforeCleanup && cancellationToken.IsCancellationRequested)
            {
                teardownCancellation ??= new OperationCanceledException(cancellationToken);
            }
        }

        critical?.Throw();

        if (cleanupFailures is null or { Count: 0 })
        {
            // A teardown hook that ended the run must not leave a passed, timed-out, or skipped result
            // behind: the run is being abandoned, so nothing about this test was established.
            if (teardownCancellation is not null)
            {
                throw teardownCancellation;
            }

            await ReportAttemptOutcomeAsync(testCase, sink, result, testOutput, currentContext, budget, cancellationToken).ConfigureAwait(false);
            return result;
        }

        // The instance and its test-scoped hooks belong to this test, so a cleanup failure is reported
        // on the test's own node instead of a synthetic one (unlike class-scope cleanup, whose instance
        // is shared). Reporting happens after disposal so a passing test is not first reported as
        // passed and then failed, and before the cancellation rethrow below so a teardown failure that
        // coexists with a cancelled run still reaches the sink.
        var reportedFailure = CombineWithCleanupFailures(result, cleanupFailures);
        AppendAttemptSummary(testOutput, budget);
        await ReportFinalExceptionAsync(
            testCase, sink, reportedFailure, cancellationToken, testOutput.GetOutput(), currentContext.Artifacts).ConfigureAwait(false);

        if (teardownCancellation is not null)
        {
            throw teardownCancellation;
        }

        // Terminal: an `[After]` hook or a disposer that throws is not fixed by retrying, and a later
        // passing attempt would silently discard the failure already reported here.
        return AttemptResult.Reported;
    }

    /// <summary>
    /// Runs the lifecycle hooks and the test method for a single attempt, without reporting to the sink.
    /// </summary>
    /// <remarks>
    /// Reporting is deferred to the caller so that it happens after instance disposal, which lets a
    /// disposal failure change the reported outcome instead of arriving after the result was published.
    /// The teardown failures and the run cancellation observed while unwinding travel back with the
    /// result for the same reason: the caller owns the sink, so it can report the failure first and
    /// propagate the cancellation afterwards without losing either.
    /// </remarks>
    private static async Task<(AttemptResult Result, List<Exception>? Failures, OperationCanceledException? Cancellation)> RunAttemptBodyAsync(
        TestCaseDescriptor testCase,
        object instance,
        ITestContext currentContext,
        CancellationToken effectiveToken,
        CancellationTokenSource? timeoutCts,
        AttemptBudget budget,
        CancellationToken cancellationToken)
    {
        var lifecycle = testCase.Lifecycle;
        var levels = EffectiveLevels(
            lifecycle.TestLevels, lifecycle.BeforeTestMethods.Count, lifecycle.AfterTestMethods.Count);
        var enteredLevels = 0;
        AttemptResult result;
        OperationCanceledException? bodyCancellation = null;
        ExceptionDispatchInfo? bodyCritical = null;
        (List<Exception>? Failures, OperationCanceledException? Cancellation) unwound = default;

        try
        {
            try
            {
                // A level is entered when the walk reaches it, before its hooks run: a [Before] that
                // threw halfway may already hold what its [After] releases, and a level that declares
                // only [After] hooks has no first [Before] to start. This is NUnit's rule, and the one
                // that makes a second [Before] failing in one class still run that class's [After].
                var before = lifecycle.BeforeTestMethods;
                var index = 0;
                for (var level = 0; level < LevelCount(levels); level++)
                {
                    budget.CheckSetupCancellation(timeoutCts, cancellationToken);
                    enteredLevels = level + 1;
                    var end = LevelEnd(levels, level, index, before.Count, isBefore: true);
                    for (; index < end; index++)
                    {
                        await ExceptionHelper.ObserveAsync(before[index](instance, effectiveToken)).ConfigureAwait(false);
                        budget.CheckSetupCancellation(timeoutCts, cancellationToken);
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
                // Execute the test method
                // TestMethod is guaranteed non-null because CheckSkipConditionsAsync validates it before execution
                if (testCase.TestMethodWithArguments is not null)
                {
                    await ExceptionHelper.ObserveAsync(testCase.TestMethodWithArguments(
                        instance,
                        currentContext.Arguments ?? Array.Empty<object?>(),
                        effectiveToken)).ConfigureAwait(false);
                }
                else
                {
                    await ExceptionHelper.ObserveAsync(testCase.TestMethod!(instance, effectiveToken)).ConfigureAwait(false);
                }

                // A body can observe the timeout and return normally. Teardown uses the run token.
                if (budget.Expired(timeoutCts))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    throw new TestTimeoutException(testCase.TimeoutMs!.Value);
                }
                result = AttemptResult.Passed;
            }
            catch (OperationCanceledException ex) when (!ExceptionHelper.IsCriticalFailure(ex) && cancellationToken.IsCancellationRequested)
            {
                // The outer run token fired (Ctrl+C / host shutdown): propagate cancellation per
                // Microsoft.Testing.Platform guidance instead of misclassifying it as an error and
                // re-executing the in-flight test under [Retry].
                //
                // With [Timeout] the body observes the linked (timeout + run) token, so the OCE can carry
                // the linked token rather than the run token. Normalize it to the run token so downstream
                // classification recognizes genuine run cancellation instead of wrapping it as a failure.
                //
                // Carried back rather than thrown from here, so the caller still reports whatever the
                // unwind below fails with before it propagates the cancellation. Throwing here would
                // leave those teardown failures with nowhere to go.
                bodyCancellation = new OperationCanceledException(Diagnostics.Message(ex), ex, cancellationToken);
                result = AttemptResult.Reported;
            }
            catch (Exception ex) when (ex is OperationCanceledException or TestTimeoutException && !ExceptionHelper.IsCriticalFailure(ex) && budget.Expired(timeoutCts))
            {
                // Timeout occurred - do not retry timeouts
                result = AttemptResult.TimedOut(ex as TestTimeoutException ?? new TestTimeoutException(testCase.TimeoutMs!.Value));
            }
            catch (TestSkippedException ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                // Runtime skip - do not retry skips
                result = AttemptResult.Skipped(ex);
            }
            catch (Exception ex) when (ExceptionHelper.IsCriticalFailure(ex))
            {
                // Captured rather than rethrown so the unwind below still runs and cannot replace it;
                // fail-fast behavior for critical exception types is preserved by rethrowing it after.
                // Asked of ExceptionHelper rather than spelled out as two catch clauses, so the set
                // cannot drift from the one every other guard in the engine uses.
                bodyCritical = ExceptionDispatchInfo.Capture(ex);
                result = AttemptResult.Reported;
            }
            catch (Exception ex)
            {
                result = AttemptResult.Retriable(ex);
            }
        }
        finally
        {
            // In a finally so that the entered levels unwind however the body ended.
            try
            {
                unwound = await UnwindLevelsAsync(
                    lifecycle.AfterTestMethods,
                    levels,
                    instance,
                    enteredLevels,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (bodyCritical is not null)
            {
                // Only a critical exception escapes the unwind, and a critical body exception must
                // propagate alone and unmasked, so this one is logged rather than allowed to replace it.
                Diagnostics.SafeWriteError(
                    $"[NextUnit] A teardown hook failed while '{testCase.Id.Value}' was already failing critically", ex);
            }
        }

        bodyCritical?.Throw();

        return (result, unwound.Failures, bodyCancellation ?? unwound.Cancellation);
    }

    /// <summary>
    /// Runs the after-hooks of the levels that were entered, derived class to base class.
    /// </summary>
    /// <returns>
    /// The failures the hooks threw and the run cancellation they observed, kept apart because a
    /// cancelled run is not a teardown failure and the two must be surfaced by different means.
    /// </returns>
    /// <remarks>
    /// The hooks are passed the RUN token, never a <c>[Timeout]</c>-linked one. Passing the linked
    /// token was rejected: by the time a timed-out attempt unwinds, the timeout source has already
    /// fired, so every hook honoring it would throw at once and <c>[After]</c> would run nowhere near
    /// the failure that needs cleaning up most. The cost is that <c>[Timeout]</c> does not bound
    /// teardown, which is also true of class and assembly teardown.
    /// </remarks>
    private static async Task<(List<Exception>? Failures, OperationCanceledException? Cancellation)> UnwindLevelsAsync(
        IReadOnlyList<LifecycleMethodDelegate> afterMethods,
        IReadOnlyList<LifecycleLevel> levels,
        object instance,
        int enteredLevels,
        CancellationToken cancellationToken)
    {
        var cancelledBefore = cancellationToken.IsCancellationRequested;
        List<Exception>? failures = null;
        OperationCanceledException? cancellation = null;

        // The entered levels are the last ones in a list stored derived to base, so the unwind is that
        // list's suffix.
        for (var index = UnwindStart(afterMethods.Count, levels, enteredLevels); index < afterMethods.Count; index++)
        {
            try
            {
                await ExceptionHelper.ObserveAsync(afterMethods[index](instance, cancellationToken)).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!ExceptionHelper.IsCriticalFailure(ex) && IsRunCancellation(ex, cancellationToken))
            {
                // A cancelled run aborting teardown is not a teardown failure, but the cancellation must
                // still surface: remember it, finish the remaining hooks, then let the caller rethrow.
                cancellation ??= ex;
            }
            catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                // A non-run-cancellation exception (including an OCE carrying a different token) is a
                // teardown failure, not run cancellation. Caught per hook so one failing hook does not
                // skip the rest of its level or the base levels below it.
                (failures ??= new List<Exception>()).Add(ex);
            }
        }

        // A hook that cancels the run and then returns normally throws nothing, so nothing was recorded
        // above and the attempt would be published as if the run were still live. Synthesize the
        // cancellation, as RunAsync does for the same shape at the end of a run. Gated on the token
        // having been live when the unwind began, so a test that ignores an already-cancelled token and
        // completes is still reported exactly as it is today.
        if (cancellation is null && !cancelledBefore && cancellationToken.IsCancellationRequested)
        {
            cancellation = new OperationCanceledException(cancellationToken);
        }

        return (failures, cancellation);
    }

    /// <summary>
    /// The levels to walk, or an empty list meaning one level holding every hook of the scope.
    /// </summary>
    /// <remarks>
    /// One level is what a test class with no annotated base class is, and what a descriptor written
    /// against the pre-3.0.0 shape means, so an empty list is the compatibility default rather than a
    /// missing value.
    /// <para>
    /// A list that is not an exact partition of both hook lists is discarded down to that same default
    /// instead of being walked. A descriptor is data the engine has to survive rather than reject, and
    /// the two ways to survive a nonsensical partition are to run some hook twice or to skip one: an
    /// invalid list running every <c>[After]</c> hook cannot leave a resource unreleased, which is the
    /// failure this whole change exists to prevent. Generated descriptors always partition exactly.
    /// </para>
    /// </remarks>
    private static IReadOnlyList<LifecycleLevel> EffectiveLevels(
        IReadOnlyList<LifecycleLevel> levels,
        int beforeCount,
        int afterCount)
    {
        if (levels.Count == 0)
        {
            return levels;
        }

        long before = 0;
        long after = 0;
        foreach (var level in levels)
        {
            if (level.BeforeCount < 0 || level.AfterCount < 0)
            {
                return Array.Empty<LifecycleLevel>();
            }

            before += level.BeforeCount;
            after += level.AfterCount;
        }

        return before == beforeCount && after == afterCount ? levels : Array.Empty<LifecycleLevel>();
    }

    /// <summary>
    /// The number of base-chain levels a scope's hooks divide into.
    /// </summary>
    private static int LevelCount(IReadOnlyList<LifecycleLevel> levels) => levels.Count == 0 ? 1 : levels.Count;

    /// <summary>
    /// Where one level's run of hooks ends, given where it starts.
    /// </summary>
    private static int LevelEnd(
        IReadOnlyList<LifecycleLevel> levels,
        int level,
        int start,
        int methodCount,
        bool isBefore)
    {
        if (levels.Count == 0)
        {
            return methodCount;
        }

        var count = isBefore ? levels[level].BeforeCount : levels[level].AfterCount;
        return (int)Math.Min((long)start + count, methodCount);
    }

    /// <summary>
    /// Where the unwind of <paramref name="enteredLevels"/> levels starts in a derived-to-base list.
    /// </summary>
    /// <remarks>
    /// Measured backwards from the end by the entered levels' own counts, so a count belonging to a
    /// level that was never entered cannot move the cut.
    /// </remarks>
    private static int UnwindStart(int methodCount, IReadOnlyList<LifecycleLevel> levels, int enteredLevels)
    {
        if (enteredLevels <= 0)
        {
            return methodCount;
        }

        if (levels.Count == 0)
        {
            return 0;
        }

        long entered = 0;
        for (var level = 0; level < enteredLevels && level < levels.Count; level++)
        {
            entered += levels[level].AfterCount;
        }

        return (int)Math.Max(0, methodCount - entered);
    }

    /// <summary>
    /// Reports a completed attempt whose instance disposed successfully.
    /// </summary>
    /// <remarks>
    /// A retriable result is deliberately not reported here: the retry loop owns that decision and
    /// reports it only after the final attempt.
    /// </remarks>
    private static Task ReportAttemptOutcomeAsync(
        TestCaseDescriptor testCase,
        ITestExecutionSink sink,
        AttemptResult result,
        TestOutputCapture testOutput,
        ITestContext currentContext,
        AttemptBudget budget,
        CancellationToken cancellationToken)
    {
        // Artifacts collected before a timeout or a runtime skip are preserved.
        var artifacts = currentContext.Artifacts;

        // A timeout ends the retry sequence, so it is the last attempt this test runs and the attempt
        // count belongs on it as much as on an exhausted budget. A pass or a runtime skip gets none:
        // neither failed after anything.
        if (result.Outcome == AttemptOutcome.TimedOut)
        {
            AppendAttemptSummary(testOutput, budget);
        }

        return result.Outcome switch
        {
            AttemptOutcome.Passed => sink.ReportPassedAsync(testCase, testOutput.GetOutput(), artifacts),
            AttemptOutcome.TimedOut => ReportFinalExceptionAsync(testCase, sink, result.Exception!, cancellationToken, testOutput.GetOutput(), artifacts, forceError: true),
            AttemptOutcome.Skipped => sink.ReportSkippedAsync(testCase.WithSkipReason(result.Exception!.Message), artifacts),
            _ => Task.CompletedTask
        };
    }

    /// <summary>
    /// Builds the exception reported when a test-scoped teardown hook or the instance disposal failed.
    /// </summary>
    /// <remarks>
    /// The attempt's own exception stays first so a cleanup failure never masks the original failure,
    /// mirroring how coexisting cleanup failures are combined for the whole run. A runtime skip is
    /// promoted to a reported failure rather than staying a skip, because a test whose cleanup failed
    /// is not merely skipped and its skip reason is the only thing the skip report would carry.
    /// </remarks>
    private static Exception CombineWithCleanupFailures(AttemptResult result, List<Exception> cleanupFailures)
    {
        if (result.Exception is null)
        {
            return cleanupFailures.Count == 1
                ? cleanupFailures[0]
                : new AggregateException("Cleaning up after the test failed.", cleanupFailures);
        }

        var message = result.Outcome switch
        {
            AttemptOutcome.Skipped => "The test was skipped at runtime and cleaning up after it failed.",
            AttemptOutcome.TimedOut => "The test timed out and cleaning up after it failed.",
            _ => "The test failed and cleaning up after it failed."
        };

        var inner = new List<Exception>(cleanupFailures.Count + 1) { result.Exception };
        inner.AddRange(cleanupFailures);
        return new AggregateException(message, inner);
    }

    /// <summary>
    /// Reports the final exception after all retry attempts are exhausted.
    /// </summary>
    /// <remarks>
    /// Callers must ensure the exception is non-null before calling this method.
    /// </remarks>
    internal static async Task ReportFinalExceptionAsync(
        TestCaseDescriptor testCase,
        ITestExecutionSink sink,
        Exception exception,
        CancellationToken cancellationToken,
        string? output = null,
        IReadOnlyList<Artifact>? artifacts = null,
        bool forceError = false)
    {
        try
        {
            var report = !forceError && exception is AssertionFailedException assertion
                ? sink.ReportFailedAsync(testCase, assertion, output, artifacts)
                : sink.ReportErrorAsync(testCase, exception, output, artifacts);
            await report.ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!ExceptionHelper.IsCriticalFailure(ex) && IsRunCancellation(ex, cancellationToken))
        {
            Diagnostics.SafeWriteError($"Reporting '{testCase.Id.Value}' was cancelled. Original failure", exception);
            throw;
        }
        catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
        {
            throw new AggregateException(
                $"Failed to report the failure of '{testCase.Id.Value}'.", exception, ex);
        }
    }

    /// <summary>
    /// Disposes a test instance if it implements IDisposable or IAsyncDisposable.
    /// </summary>
    private static ValueTask DisposeInstanceAsync(object instance) => DisposeHelper.DisposeAsync(instance);

    private static void CaptureCritical(ref ExceptionDispatchInfo? primary, Exception failure)
    {
        if (primary is null)
        {
            primary = ExceptionDispatchInfo.Capture(failure);
        }
        else
        {
            Diagnostics.SafeWriteError("An additional critical failure occurred during test cleanup", failure);
        }
    }

    /// <summary>
    /// Result of checking skip conditions before test execution.
    /// </summary>
    private readonly struct SkipCheckResult
    {
        public bool ShouldReturn { get; init; }

        public static SkipCheckResult Skip => new() { ShouldReturn = true };
        public static SkipCheckResult Continue => new() { ShouldReturn = false };
    }

    /// <summary>
    /// Result of a single test attempt.
    /// </summary>
    private readonly struct AttemptResult
    {
        /// <summary>The outcome of the test attempt.</summary>
        public AttemptOutcome Outcome { get; init; }

        /// <summary>The exception that caused the failure, if any.</summary>
        public Exception? Exception { get; init; }

        /// <summary>Whether the result is terminal (should not retry).</summary>
        public bool IsTerminal => Outcome != AttemptOutcome.Retriable;

        /// <summary>Test passed successfully (terminal, no retry).</summary>
        public static AttemptResult Passed => new() { Outcome = AttemptOutcome.Passed };

        /// <summary>Test was skipped at runtime (terminal, no retry).</summary>
        public static AttemptResult Skipped(TestSkippedException ex) => new() { Outcome = AttemptOutcome.Skipped, Exception = ex };

        /// <summary>Test timed out (terminal, no retry).</summary>
        public static AttemptResult TimedOut(TestTimeoutException ex) => new() { Outcome = AttemptOutcome.TimedOut, Exception = ex };

        /// <summary>The attempt outcome was already reported to the sink (terminal, no retry).</summary>
        public static AttemptResult Reported => new() { Outcome = AttemptOutcome.Reported };

        /// <summary>Test failed with a retriable exception.</summary>
        public static AttemptResult Retriable(Exception ex) => new() { Outcome = AttemptOutcome.Retriable, Exception = ex };
    }

    /// <summary>
    /// Represents the outcome of a single test attempt.
    /// </summary>
    private enum AttemptOutcome
    {
        /// <summary>Test passed successfully.</summary>
        Passed,

        /// <summary>Test was skipped at runtime.</summary>
        Skipped,

        /// <summary>Test timed out.</summary>
        TimedOut,

        /// <summary>The result was already reported to the sink and needs no further reporting.</summary>
        Reported,

        /// <summary>Test failed and may be retried.</summary>
        Retriable
    }

    /// <summary>
    /// Ensures class-level setup methods have been executed for the test class, recording a setup
    /// failure on the class context rather than letting it end the run.
    /// </summary>
    private async Task EnsureClassSetupAsync(TestCaseDescriptor testCase, CancellationToken cancellationToken)
    {
        if (testCase.Lifecycle.BeforeClassMethods.Count == 0 &&
            testCase.Lifecycle.AfterClassMethods.Count == 0)
        {
            return;
        }

        var testClass = testCase.TestClass;

        var context = _classContexts.GetOrAdd(testClass, static (_, test) => new ClassExecutionContext
        {
            Lifecycle = test.Lifecycle,
            RepresentativeTest = test,
            SetupLock = new SemaphoreSlim(1, 1)
        }, testCase);

        if (Volatile.Read(ref context.SetupExecuted))
        {
            return;
        }

        // Use semaphore to ensure class setup runs only once even in parallel execution
        await context.SetupLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Execute BeforeClass methods if not already done
            if (!context.SetupExecuted)
            {
                try
                {
                    // GetOrAdd can run several factories. Only the setup lock's owner creates the fixture.
                    context.Instance = context.Lifecycle.ClassInstanceFactory is { } create
                        ? create(NullTestOutput.Instance, NullTestContext.Instance)
                        : TestInstanceActivator.Create(context.RepresentativeTest, NullTestOutput.Instance, NullTestContext.Instance);
                    var before = context.Lifecycle.BeforeClassMethods;
                    var levels = EffectiveLevels(
                        context.Lifecycle.ClassLevels, before.Count, context.Lifecycle.AfterClassMethods.Count);
                    var index = 0;
                    for (var level = 0; level < LevelCount(levels); level++)
                    {
                        // Published before the level's hooks run, and volatile like SetupExecuted, so a
                        // setup failure still leaves cleanup able to see which levels it has to unwind.
                        //
                        // A high-water mark, because a setup ending in run cancellation or a critical
                        // exception leaves SetupExecuted false and another test of the same class can
                        // therefore start the setup over; a recorded setup failure cannot, since it
                        // sets SetupExecuted exactly as a passing setup does. A level the earlier
                        // attempt entered still has to unwind whether or not the later one reached it,
                        // so the count only ever rises. Read-then-write is safe: this runs under
                        // SetupLock, so only one setup is in flight at a time.
                        if (level + 1 > Volatile.Read(ref context.EnteredLevels))
                        {
                            Volatile.Write(ref context.EnteredLevels, level + 1);
                        }

                        var end = LevelEnd(levels, level, index, before.Count, isBefore: true);
                        for (; index < end; index++)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            await ExceptionHelper.ObserveAsync(before[index](context.Instance, cancellationToken)).ConfigureAwait(false);
                            cancellationToken.ThrowIfCancellationRequested();
                        }
                    }
                }
                catch (TestSkippedException ex) when (!ExceptionHelper.IsCriticalFailure(ex))
                {
                    // Class setup requested skip - all tests in this class will be skipped
                    context.SkipReason = ex.Message;
                }
                catch (Exception ex) when (
                    !ExceptionHelper.IsCriticalFailure(ex) &&
                    !(ex is OperationCanceledException cancellation && IsRunCancellation(cancellation, cancellationToken)))
                {
                    // Recorded instead of propagated, so one broken fixture costs its own class and
                    // nothing else: this used to escape RunAsync and end the run, and every other class
                    // in the assembly with it. CheckSkipConditionsAsync fails each test of this class
                    // with it.
                    //
                    // Run cancellation is excluded by the filter rather than caught and rethrown: it is
                    // the run ending rather than this class failing, so it must still stop every other
                    // class, and a filter leaves it to propagate with the first-chance debugger
                    // behavior intact. IsCriticalFailure, not IsCriticalException, because this catch
                    // is broad in order to keep the run going, and an OutOfMemoryException wrapped in
                    // an AggregateException must not be reported as one class's bad fixture.
                    context.SetupFailure = ex;
                }

                // Written after a recorded failure exactly as after a pass: the setup is attempted once
                // for the class, so a failed one is not silently re-run by the next test.
                Volatile.Write(ref context.SetupExecuted, true);
            }
        }
        finally
        {
            context.SetupLock.Release();
        }
    }

    /// <summary>
    /// Executes class-level teardown and disposes class instances.
    /// </summary>
    /// <returns>
    /// The run cancellation observed during cleanup (if any) and every sink-reporting failure, so the
    /// caller can surface a teardown failure even when it could not be delivered to the sink.
    /// </returns>
    private async Task<(OperationCanceledException? Cancellation, List<Exception> Failures)> CleanupClassInstancesAsync(
        ITestExecutionSink sink, CancellationToken cancellationToken)
    {
        OperationCanceledException? cancellation = null;

        // Collect failures while every hook and disposal runs; report only after all cleanup finishes,
        // so a sink failure cannot abort remaining disposal, classes, or assembly teardown.
        var reports = new List<(TestCaseDescriptor Test, Exception Error)>();

        foreach (var kvp in _classContexts)
        {
            var context = kvp.Value;
            if (context.Instance is null && Volatile.Read(ref context.EnteredLevels) == 0)
            {
                context.SetupLock.Dispose();
                continue;
            }

            // Only the levels whose class setup was entered unwind: a class whose base setup failed
            // never ran the derived one, so the derived teardown has nothing to tear down and would be
            // running against a half-built fixture. Catches per hook live in the shared unwind, so a
            // hook observing cancellation (or failing) does not skip the remaining AfterClass hooks.
            ExceptionDispatchInfo? critical = null;
            try
            {
                var (unwindFailures, unwindCancellation) = await UnwindLevelsAsync(
                    context.Lifecycle.AfterClassMethods,
                    EffectiveLevels(
                        context.Lifecycle.ClassLevels,
                        context.Lifecycle.BeforeClassMethods.Count,
                        context.Lifecycle.AfterClassMethods.Count),
                    context.Instance!,
                    Volatile.Read(ref context.EnteredLevels),
                    cancellationToken).ConfigureAwait(false);

                cancellation ??= unwindCancellation;
                var teardownErrors = unwindFailures ?? new List<Exception>();

                if (teardownErrors.Count > 0)
                {
                    // Aggregate all hook failures for one class into a single node so multiple failures do
                    // not collide on the same "[ClassTeardown]" identity.
                    reports.Add((
                        CreateClassScopeTest(context.RepresentativeTest, "ClassTeardown"),
                        teardownErrors.Count == 1
                            ? teardownErrors[0]
                            : new AggregateException("One or more class teardown methods failed.", teardownErrors)));
                }
            }
            catch (Exception ex) when (ExceptionHelper.IsCriticalFailure(ex))
            {
                critical = ExceptionDispatchInfo.Capture(ex);
            }

            try
            {
                // Dispose instance regardless of any AfterClass failure above.
                await DisposeHelper.DisposeAsync(context.Instance).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                // Disposal is not passed the run token, so an OCE from a disposer is its own cancellation,
                // not run cancellation; treat every non-critical disposal failure as a cleanup failure.
                reports.Add((CreateClassScopeTest(context.RepresentativeTest, "ClassDispose"), ex));
            }
            catch (Exception ex) when (critical is not null)
            {
                Diagnostics.SafeWriteError("Class disposal failed during critical teardown", ex);
            }
            finally
            {
                context.SetupLock.Dispose();
            }

            critical?.Throw();
        }

        // _assemblySetupLock is deliberately NOT disposed here. Its lifetime is the engine's, not a
        // single run's: NextUnitFramework holds one engine in a readonly field and reuses it for every
        // request the platform issues, so disposing the lock at the end of a run would make the next
        // run throw ObjectDisposedException on the assembly-setup gate. Per-class SetupLock instances
        // above are different - they belong to the class contexts this cleanup discards.

        // Report only after all cleanup is complete; guard each report so a sink failure does not
        // prevent the remaining failures from being surfaced. A sink failure is collected (not merely
        // logged) so the caller can fail the run: otherwise a teardown failure whose report also failed
        // would be silently lost.
        var reportFailures = new List<Exception>();
        foreach (var (test, error) in reports)
        {
            try
            {
                await sink.ReportErrorAsync(test, error).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                Diagnostics.SafeWriteError($"[NextUnit] Failed to report class cleanup error for '{test.Id.Value}'", ex);

                // Preserve BOTH the original cleanup error and the sink failure; reporting the sink
                // failure alone would silently lose the teardown/dispose exception it was carrying.
                reportFailures.Add(new AggregateException(
                    $"Failed to report class cleanup error for '{test.Id.Value}'.", error, ex));
            }
        }

        return (cancellation, reportFailures);
    }

    /// <summary>
    /// Builds a synthetic node describing a class-scope cleanup failure.
    /// </summary>
    /// <remarks>
    /// A dedicated node keeps an already-passed test from being retroactively failed while still
    /// surfacing the failure through the same sink used for per-test failures. Teardown and disposal
    /// use distinct node identities so two failures on the same class do not collide.
    /// </remarks>
    private static TestCaseDescriptor CreateClassScopeTest(
        TestCaseDescriptor representativeTest,
        string scope)
    {
        return new TestCaseDescriptor
        {
            Id = new TestCaseId($"{representativeTest.TestClass.FullName ?? representativeTest.TestClass.Name}.[{scope}]"),
            DisplayName = $"{representativeTest.TestClass.Name} ({scope})",
            TestClass = representativeTest.TestClass,
            MethodName = scope
        };
    }

    /// <summary>
    /// Holds execution context for a test class.
    /// </summary>
    private sealed class ClassExecutionContext
    {
        public object? Instance { get; set; }
        public LifecycleInfo Lifecycle { get; init; } = null!;
        public TestCaseDescriptor RepresentativeTest { get; init; } = null!;
        public bool SetupExecuted;
        public string? SkipReason { get; set; }

        /// <summary>
        /// The exception the class setup failed with, reported against every test of the class.
        /// </summary>
        /// <remarks>
        /// Written under <see cref="SetupLock"/> before <see cref="SetupExecuted"/> is published, so a
        /// reader that saw the volatile flag set has seen this too - the publication order
        /// <see cref="SkipReason"/> already relies on.
        /// </remarks>
        public Exception? SetupFailure { get; set; }
        public SemaphoreSlim SetupLock { get; init; } = null!;

        /// <summary>How many base-chain levels of the class setup were entered, for the unwind.</summary>
        public int EnteredLevels;
    }

    /// <summary>
    /// A sink wrapper that tracks test outcomes and reports them to the scheduler.
    /// </summary>
    private sealed class OutcomeTrackingSink : ITestExecutionSink
    {
        private readonly ITestExecutionSink _inner;
        private readonly ParallelScheduler _scheduler;

        public OutcomeTrackingSink(ITestExecutionSink inner, ParallelScheduler scheduler)
        {
            _inner = inner;
            _scheduler = scheduler;
        }

        public Task ReportPassedAsync(TestCaseDescriptor test, string? output = null, IReadOnlyList<Artifact>? artifacts = null)
        {
            _scheduler.ReportOutcome(test.Id, TestOutcome.Passed);
            return _inner.ReportPassedAsync(test, output, artifacts);
        }

        public Task ReportFailedAsync(TestCaseDescriptor test, AssertionFailedException ex, string? output = null, IReadOnlyList<Artifact>? artifacts = null)
        {
            _scheduler.ReportOutcome(test.Id, TestOutcome.Failed);
            return _inner.ReportFailedAsync(test, ex, output, artifacts);
        }

        public Task ReportErrorAsync(TestCaseDescriptor test, Exception ex, string? output = null, IReadOnlyList<Artifact>? artifacts = null)
        {
            _scheduler.ReportOutcome(test.Id, TestOutcome.Error);
            return _inner.ReportErrorAsync(test, ex, output, artifacts);
        }

        public Task ReportSkippedAsync(TestCaseDescriptor test, IReadOnlyList<Artifact>? artifacts = null)
        {
            _scheduler.ReportOutcome(test.Id, TestOutcome.Skipped);
            return _inner.ReportSkippedAsync(test, artifacts);
        }
    }
}
