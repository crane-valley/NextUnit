using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using NextUnit.Core;

namespace NextUnit.Internal;

internal interface ITestExecutionSink
{
    public Task ReportPassedAsync(TestCaseDescriptor test, TestResultDetails details = default);

    public Task ReportFailedAsync(TestCaseDescriptor test, AssertionFailedException ex, TestResultDetails details = default);

    public Task ReportErrorAsync(TestCaseDescriptor test, Exception ex, TestResultDetails details = default);

    public Task ReportSkippedAsync(TestCaseDescriptor test, TestResultDetails details = default);
}

internal sealed class TestExecutionEngine
{
    private static readonly ConditionalWeakTable<Assembly, string> _assemblyNames = new();
    private readonly ConcurrentDictionary<Type, ClassExecutionContext> _classContexts = new();

    private int _runInProgress;
    private int _outputLimit;
    private Dictionary<ITestDataReference, object?[]>? _loadedArguments;
    private string? _assemblySkipReason;
    private Dictionary<object, Exception>? _skipConditionFailures;
    private readonly List<LifecycleMethodDelegate> _assemblyBeforeMethods = new();
    private readonly List<LifecycleMethodDelegate> _assemblyAfterMethods = new();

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

    public async Task RunAsync(
        IEnumerable<TestCaseDescriptor> testCases,
        ITestExecutionSink sink,
        CancellationToken cancellationToken)
    {
        // Claimed before testCases is enumerated. If that threw first, nothing would release a later claim.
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
            _loadedArguments = null;
            _skipConditionFailures = null;
            Interlocked.Exchange(ref _runInProgress, 0);
        }
    }

    private async Task RunCoreAsync(
        IEnumerable<TestCaseDescriptor> testCases,
        ITestExecutionSink sink,
        CancellationToken cancellationToken)
    {
        _outputLimit = TestOutputCapture.ResolveLimit();
        var testCasesList = ApplySkipConditions(testCases, out var conditionBlockedTest, cancellationToken);

        // Before assembly setup, so a deferred source sees as little of the lifecycle as possible.
        HashSet<TestCaseId>? unsuccessfulMethods = null;
        if (testCasesList.Exists(RequiresDeferredExpansion))
        {
            (testCasesList, unsuccessfulMethods) = await ExpandDeferredDataSourcesAsync(testCasesList, sink, cancellationToken).ConfigureAwait(false);
        }

        var plan = ParallelScheduler.Plan(testCasesList, unsuccessfulMethods, cancellationToken);
        // A stale batch must fail before any of its tests runs, so validation comes before the first load.
        if (testCasesList.Exists(test => test.DataRequest is not null && !IsBlocked(test)) &&
            !await PrepareTestDataAsync(testCasesList, sink, cancellationToken).ConfigureAwait(false))
        {
            return;
        }
        var trackingSink = plan.Tracker is null ? sink : new OutcomeTrackingSink(sink, plan.Tracker);

        // Captured, because throwing from a finally would overwrite the exception in flight.
        ExceptionDispatchInfo? bodyFailure = null;
        ExceptionDispatchInfo? cleanupCritical = null;
        OperationCanceledException? cleanupCancellation = null;
        List<Exception>? cleanupFailures = null;
        var assemblyEntered = false;

        try
        {
            Exception? setupFailure = null;
            if (testCasesList.Count != 0 && !(conditionBlockedTest && testCasesList.TrueForAll(IsBlocked)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                // An after-only scope still needs teardown, as does a setup that fails partway.
                assemblyEntered = true;
                if (_assemblyBeforeMethods.Count != 0)
                {
                    setupFailure = await ExecuteAssemblySetupAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            if (setupFailure is not null)
            {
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
                        var failure = FindConditionFailure(test) ?? setupFailure;
                        await ReportFinalExceptionAsync(test, trackingSink, failure, cancellationToken, forceError: true).ConfigureAwait(false);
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
                await foreach (var batch in plan.Batches.ConfigureAwait(false))
                {
                    await ExecuteBatchAsync(batch, trackingSink, cancellationToken).ConfigureAwait(false);
                }
            }

            // The last test may ignore the token, and no further iteration would notice the cancellation.
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (Exception ex)
        {
            bodyFailure = ExceptionDispatchInfo.Capture(ex);
        }
        finally
        {
            try
            {
                if (!_classContexts.IsEmpty)
                {
                    (cleanupCancellation, cleanupFailures) = await CleanupClassInstancesAsync(trackingSink, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                cleanupCritical ??= ExceptionDispatchInfo.Capture(ex);
            }

            try
            {
                if (assemblyEntered && _assemblyAfterMethods.Count != 0)
                {
                    var (assemblyCancellation, assemblyFailures) = await ExecuteAssemblyTeardownAsync(testCasesList, trackingSink, cancellationToken).ConfigureAwait(false);
                    cleanupCancellation ??= assemblyCancellation;
                    (cleanupFailures ??= []).AddRange(assemblyFailures);
                }
            }
            catch (Exception ex)
            {
                cleanupCritical ??= ExceptionDispatchInfo.Capture(ex);
            }

            _classContexts.Clear();
            _assemblySkipReason = null;
        }

        // A critical exception must propagate alone and unmasked.
        if (bodyFailure is not null && ExceptionHelper.IsCriticalFailure(bodyFailure.SourceException))
        {
            bodyFailure.Throw();
        }

        cleanupCritical?.Throw();

        // The final teardown hook can cancel the token and return normally, so nothing has recorded it.
        var bodyIsRunCancellation = bodyFailure?.SourceException is OperationCanceledException bodyOce
            && IsRunCancellation(bodyOce, cancellationToken);
        if (cancellationToken.IsCancellationRequested && cleanupCancellation is null && !bodyIsRunCancellation)
        {
            cleanupCancellation = new OperationCanceledException(cancellationToken);
        }

        if (bodyFailure is not null || cleanupCancellation is not null || cleanupFailures is { Count: > 0 })
        {
            ThrowCombinedFailure(bodyFailure?.SourceException, cleanupCancellation, cleanupFailures ?? [], cancellationToken);
        }
    }

    private List<TestCaseDescriptor> ApplySkipConditions(
        IEnumerable<TestCaseDescriptor> testCases, out bool blockedTest, CancellationToken cancellationToken)
    {
        var tests = testCases.ToList();
        blockedTest = false;
        Dictionary<object, string?>? reasons = null;
        for (var i = 0; i < tests.Count; i++)
        {
            if (tests[i] is not { IsSkipped: false, SkipCondition: { } condition } test)
            {
                continue;
            }

            var key = ConditionKey(test);
            if (!(reasons ??= []).TryGetValue(key, out var reason))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    reason = condition();
                }
                catch (Exception ex) when (
                    !ExceptionHelper.IsCriticalFailure(ex) &&
                    !(ex is OperationCanceledException cancellation && IsRunCancellation(cancellation, cancellationToken)))
                {
                    (_skipConditionFailures ??= []).Add(key, ex);
                    blockedTest = true;
                }

                reasons.Add(key, reason);
            }

            if (reason is not null)
            {
                tests[i] = test.WithSkipReason(reason);
                blockedTest = true;
            }
        }

        return tests;
    }

    private static object ConditionKey(TestCaseDescriptor test) => (object?)test.MethodMetadata ?? test.SkipCondition!;

    private Exception? FindConditionFailure(TestCaseDescriptor test) =>
        test.SkipCondition is null ? null : _skipConditionFailures?.GetValueOrDefault(ConditionKey(test));

    private bool IsBlocked(TestCaseDescriptor test) => test.IsSkipped || FindConditionFailure(test) is not null;

    private static bool IsRunCancellation(OperationCanceledException exception, CancellationToken cancellationToken) =>
        RunCancellationClassifier.IsRunCancellation(exception, cancellationToken);

    private async ValueTask<bool> PrepareTestDataAsync(
        List<TestCaseDescriptor> cases, ITestExecutionSink sink, CancellationToken token)
    {
        // Never keep loaded values on the cached descriptor: a later request must verify the revision again.
        var loaded = new Dictionary<ITestDataReference, object?[]>(ReferenceEqualityComparer.Instance);
        foreach (var test in cases)
        {
            if (IsBlocked(test) || test.DataRequest is not { } request)
            {
                continue;
            }
            token.ThrowIfCancellationRequested();
            try
            {
                await request.PrepareAsync(loaded, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                token.ThrowIfCancellationRequested();
                await ReportFinalExceptionAsync(test, sink, ex, token, forceError: true).ConfigureAwait(false);
                foreach (var other in cases)
                {
                    token.ThrowIfCancellationRequested();
                    if (FindConditionFailure(other) is { } conditionFailure)
                    {
                        await ReportFinalExceptionAsync(other, sink, conditionFailure, token, forceError: true).ConfigureAwait(false);
                    }
                    else if (!ReferenceEquals(other, test))
                    {
                        await sink.ReportSkippedAsync(other.IsSkipped ? other :
                            other.WithSkipReason("A selected test data reference could not be loaded.")).ConfigureAwait(false);
                    }
                }
                token.ThrowIfCancellationRequested();
                return false;
            }
        }
        _loadedArguments = loaded;
        return true;
    }

    private async ValueTask<(List<TestCaseDescriptor> Cases, HashSet<TestCaseId>? UnsuccessfulMethods)> ExpandDeferredDataSourcesAsync(
        List<TestCaseDescriptor> testCases,
        ITestExecutionSink sink,
        CancellationToken cancellationToken)
    {
        var expanded = new List<TestCaseDescriptor>(testCases.Count);
        HashSet<TestCaseId>? unsuccessfulMethods = null;

        foreach (var testCase in testCases)
        {
            if (!RequiresDeferredExpansion(testCase))
            {
                expanded.Add(testCase);
                continue;
            }

            if (FindConditionFailure(testCase) is { } conditionFailure)
            {
                await ReportFinalExceptionAsync(testCase, sink, conditionFailure, cancellationToken, forceError: true).ConfigureAwait(false);
                (unsuccessfulMethods ??= []).Add(new TestCaseId(testCase.DeferredDataSource!.BaseId));
                continue;
            }

            IReadOnlyList<TestCaseDescriptor> rows;

            // Only the expansion is inside the try, or a sink failure would be reported as a data source error.
            try
            {
                rows = await TestDataExpander
                    .ExpandDeferredAsync(testCase.DeferredDataSource!, cancellationToken)
                    .ConfigureAwait(false);
            }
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
                // Discovery already showed this placeholder, so it must report something. Skipped matches a source without rows.
                await sink.ReportSkippedAsync(
                    testCase.WithSkipReason(
                        $"The deferred data source '{testCase.DeferredDataSource!.DataSourceName}' produced no rows."))
                    .ConfigureAwait(false);
                (unsuccessfulMethods ??= []).Add(new TestCaseId(testCase.DeferredDataSource!.BaseId));
                continue;
            }

            // Appending in place would leave partial rows behind when a source fails halfway.
            expanded.AddRange(rows);
        }

        return (expanded, unsuccessfulMethods);
    }

    private static bool RequiresDeferredExpansion(TestCaseDescriptor testCase) =>
        testCase.DeferredDataSource is not null && !testCase.IsSkipped;

    private static void ThrowCombinedFailure(
        Exception? bodyException,
        OperationCanceledException? cleanupCancellation,
        List<Exception> cleanupFailures,
        CancellationToken cancellationToken)
    {
        // An OperationCanceledException with a foreign token is a normal failure, not run cancellation.
        OperationCanceledException? bodyCancellation =
            bodyException is OperationCanceledException oce && IsRunCancellation(oce, cancellationToken)
                ? oce
                : null;
        var cancellation = bodyCancellation ?? cleanupCancellation;

        var failures = new List<Exception>();
        if (bodyException is not null && !ReferenceEquals(bodyException, bodyCancellation))
        {
            failures.Add(RunCancellationClassifier.ToFailure(
                bodyException,
                "A run operation threw OperationCanceledException that does not represent run cancellation."));
        }

        failures.AddRange(cleanupFailures);

        if (failures.Count == 0)
        {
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
            foreach (var test in batch.Tests)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await ExecuteSingleAsync(test, sink, cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            var options = new ParallelOptions
            {
                MaxDegreeOfParallelism = batch.MaxDegreeOfParallelism,
                CancellationToken = cancellationToken
            };

            // Parallel.ForEachAsync can surface just one worker error, or only the cancellation.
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

    private async Task<Exception?> ExecuteAssemblySetupAsync(CancellationToken cancellationToken)
    {
        try
        {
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

    private async Task<(OperationCanceledException? Cancellation, List<Exception> Failures)> ExecuteAssemblyTeardownAsync(
        List<TestCaseDescriptor> testCases, ITestExecutionSink sink, CancellationToken cancellationToken)
    {
        OperationCanceledException? cancellation = null;
        var failures = new List<Exception>();

        foreach (var afterMethod in _assemblyAfterMethods)
        {
            try
            {
                await ExceptionHelper.ObserveAsync(afterMethod(null!, cancellationToken)).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!ExceptionHelper.IsCriticalFailure(ex) && IsRunCancellation(ex, cancellationToken))
            {
                cancellation ??= ex;
            }
            catch (OperationCanceledException ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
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

            return (cancellation, new List<Exception>
            {
                new AggregateException(
                    $"Failed to report assembly teardown error for '{teardownNode.Id.Value}'.", error, ex)
            });
        }
    }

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

    private async Task ExecuteSingleAsync(
        TestCaseDescriptor testCase,
        ITestExecutionSink sink,
        CancellationToken cancellationToken)
    {
        var skipResult = await CheckSkipConditionsAsync(testCase, sink, cancellationToken).ConfigureAwait(false);
        if (skipResult.ShouldReturn)
        {
            return;
        }

        await ExecuteWithRetryAsync(testCase, sink, cancellationToken).ConfigureAwait(false);
    }

    private async Task<SkipCheckResult> CheckSkipConditionsAsync(
        TestCaseDescriptor testCase,
        ITestExecutionSink sink,
        CancellationToken cancellationToken)
    {
        if (testCase.IsSkipped)
        {
            await sink.ReportSkippedAsync(testCase).ConfigureAwait(false);
            return SkipCheckResult.Skip;
        }

        if (FindConditionFailure(testCase) is { } conditionFailure)
        {
            await ReportFinalExceptionAsync(testCase, sink, conditionFailure, cancellationToken, forceError: true).ConfigureAwait(false);
            return SkipCheckResult.Skip;
        }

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

        if (testCase.Lifecycle.BeforeClassMethods.Count != 0 || testCase.Lifecycle.AfterClassMethods.Count != 0)
        {
            await EnsureClassSetupAsync(testCase, cancellationToken).ConfigureAwait(false);
        }
        cancellationToken.ThrowIfCancellationRequested();

        if (_classContexts.TryGetValue(testCase.TestClass, out var classContext))
        {
            if (classContext.SetupFailure is { } setupFailure)
            {
                await ReportFinalExceptionAsync(testCase, sink, setupFailure, cancellationToken, forceError: true).ConfigureAwait(false);
                return SkipCheckResult.Skip;
            }

            if (classContext.SkipReason is not null)
            {
                await sink.ReportSkippedAsync(testCase.WithSkipReason(classContext.SkipReason)).ConfigureAwait(false);
                return SkipCheckResult.Skip;
            }
        }

        return SkipCheckResult.Continue;
    }

    private TestContextCapture CreateTestContext(
        TestCaseDescriptor testCase,
        CancellationToken effectiveToken,
        TestOutputCapture testOutput,
        int retryAttempt)
    {
        var arguments = testCase.DataRequest is { } request ? _loadedArguments![request.Reference] : testCase.Arguments;
        return new TestContextCapture(
            testName: testCase.MethodName,
            className: testCase.TestClass.Name,
            assemblyName: _assemblyNames.GetValue(
                testCase.TestClass.Assembly,
                static assembly => assembly.GetName().Name ?? ""),
            fullyQualifiedName: testCase.Id.Value,
            categories: testCase.Categories,
            tags: testCase.Tags,
            arguments: arguments is { Length: > 0 } ? [.. arguments] : arguments,
            timeoutMs: testCase.TimeoutMs,
            repeatIndex: testCase.RepeatIndex,
            retryAttempt: retryAttempt,
            cancellationToken: effectiveToken,
            output: testOutput);
    }

    private async Task ExecuteWithRetryAsync(
        TestCaseDescriptor testCase,
        ITestExecutionSink sink,
        CancellationToken cancellationToken)
    {
        // A hand-built descriptor or a suppressed NU0017 can carry a count that would skip the loop.
        var maxAttempts = Math.Max(1, testCase.Retry.Count ?? 1);
        var retryDelayMs = testCase.Retry.DelayMs;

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

        IRetryPolicy? policy = null;
        var timer = new TestExecutionTimer();

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            // Entered per attempt, so a culture changed by one attempt cannot affect the next.
            using var cultureScope = CultureScope.Enter(declaredCulture, declaredUICulture);

            // One source shared by all retries would start later attempts already cancelled.
            var budget = new AttemptBudget(attempt, maxAttempts, testCase.TimeoutMs);
            using var timeoutCts = testCase.TimeoutMs.HasValue
                ? new CancellationTokenSource(testCase.TimeoutMs.Value)
                : null;
            using var attemptSource = timeoutCts is not null || cancellationToken.CanBeCanceled
                ? new CancellationTokenSource()
                : null;
            var effectiveToken = attemptSource?.Token ?? cancellationToken;

            var testOutput = TestOutputCapture.Create(_outputLimit);
            var testContext = CreateTestContext(testCase, effectiveToken, testOutput, attempt);
            using var contextScope = TestContext.Enter(testContext);

            var attemptResult = await ExecuteSingleAttemptAsync(
                testCase, sink, testContext, attemptSource, timeoutCts, testOutput, budget, timer, cancellationToken).ConfigureAwait(false);

            if (attemptResult.IsTerminal)
            {
                return;
            }

            // Run cancellation supersedes the failure of the attempt it interrupted.
            cancellationToken.ThrowIfCancellationRequested();

            var failure = attemptResult.Exception
                ?? throw new InvalidOperationException("Retriable attempt result must have a non-null exception.");

            // After the last attempt, a throwing policy could only turn an ordinary failure into an aggregate.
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

                cancellationToken.ThrowIfCancellationRequested();

                if (decision.PolicyFailure is not null)
                {
                    AppendAttemptSummary(testOutput, budget);
                    await ReportFinalExceptionAsync(
                        testCase,
                        sink,
                        new AggregateException(
                            "The test failed and the retry policy threw while deciding whether to retry.",
                            failure,
                            decision.PolicyFailure),
                        cancellationToken,
                        timer.Capture(testOutput, testContext)).ConfigureAwait(false);
                    return;
                }

                if (decision.ShouldRetry)
                {
                    if (retryDelayMs > 0)
                    {
                        await Task.Delay(retryDelayMs, cancellationToken).ConfigureAwait(false);
                    }

                    continue;
                }
            }

            AppendAttemptSummary(testOutput, budget);
            await ReportFinalExceptionAsync(
                testCase, sink, failure, cancellationToken, timer.Capture(testOutput, testContext)).ConfigureAwait(false);
            return;
        }

        throw new InvalidOperationException("Unreachable code path in ExecuteWithRetryAsync: no terminal attempt result was produced.");
    }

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
            throw;
        }
        catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
        {
            return new RetryDecision { PolicyFailure = ex, Policy = policy };
        }
    }

    private static void AppendAttemptSummary(TestOutputCapture testOutput, AttemptBudget budget)
    {
        if (budget.MaxAttempts <= 1)
        {
            return;
        }

        testOutput.WriteFrameworkLine(
            $"[NextUnit] Test failed after {budget.Attempt} of {budget.MaxAttempts} attempts.");
    }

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

    private readonly struct RetryDecision
    {
        public bool ShouldRetry { get; init; }

        public Exception? PolicyFailure { get; init; }

        public IRetryPolicy? Policy { get; init; }
    }

    // A callback can finish the test on the cancelling thread, and waiting for its registration there
    // returns at once. CancelAsync gives a separate completion task.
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

    private async Task<AttemptResult> ExecuteSingleAttemptAsync(
        TestCaseDescriptor testCase,
        ITestExecutionSink sink,
        TestContextCapture currentContext,
        CancellationTokenSource? attemptSource,
        CancellationTokenSource? timeoutCts,
        TestOutputCapture testOutput,
        AttemptBudget budget,
        TestExecutionTimer timer,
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
                activated = true;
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
            // The run is being abandoned, so nothing about this test was established.
            if (teardownCancellation is not null)
            {
                throw teardownCancellation;
            }

            await ReportAttemptOutcomeAsync(testCase, sink, result, testOutput, currentContext, budget, timer, cancellationToken).ConfigureAwait(false);
            return result;
        }

        // Reported after disposal, so a test is not published as passed and then failed.
        var reportedFailure = CombineWithCleanupFailures(result, cleanupFailures);
        AppendAttemptSummary(testOutput, budget);
        await ReportFinalExceptionAsync(
            testCase, sink, reportedFailure, cancellationToken, timer.Capture(testOutput, currentContext)).ConfigureAwait(false);

        if (teardownCancellation is not null)
        {
            throw teardownCancellation;
        }

        // Terminal: a later passing attempt would discard the failure already reported here.
        return AttemptResult.Reported;
    }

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
                // Entered before its hooks run: a [Before] that threw halfway may hold what its [After] releases.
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

                if (budget.Expired(timeoutCts))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    throw new TestTimeoutException(testCase.TimeoutMs!.Value);
                }
                result = AttemptResult.Passed;
            }
            catch (OperationCanceledException ex) when (!ExceptionHelper.IsCriticalFailure(ex) && cancellationToken.IsCancellationRequested)
            {
                // With [Timeout] the exception can carry the linked token, so the run token itself is checked.
                bodyCancellation = new OperationCanceledException(Diagnostics.Message(ex), ex, cancellationToken);
                result = AttemptResult.Reported;
            }
            catch (Exception ex) when (ex is OperationCanceledException or TestTimeoutException && !ExceptionHelper.IsCriticalFailure(ex) && budget.Expired(timeoutCts))
            {
                result = AttemptResult.TimedOut(ex as TestTimeoutException ?? new TestTimeoutException(testCase.TimeoutMs!.Value));
            }
            catch (TestSkippedException ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                result = AttemptResult.Skipped(ex);
            }
            catch (Exception ex) when (ExceptionHelper.IsCriticalFailure(ex))
            {
                // Captured, so the unwind below still runs and cannot replace it.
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
                // The critical exception of the body must propagate alone, so this one is only logged.
                Diagnostics.SafeWriteError(
                    $"[NextUnit] A teardown hook failed while '{testCase.Id.Value}' was already failing critically", ex);
            }
        }

        bodyCritical?.Throw();

        return (result, unwound.Failures, bodyCancellation ?? unwound.Cancellation);
    }

    // The hooks get the run token: the [Timeout] token has already fired when a timed-out attempt unwinds.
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

        // The list is stored derived to base, so the entered levels are its suffix.
        for (var index = UnwindStart(afterMethods.Count, levels, enteredLevels); index < afterMethods.Count; index++)
        {
            try
            {
                await ExceptionHelper.ObserveAsync(afterMethods[index](instance, cancellationToken)).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!ExceptionHelper.IsCriticalFailure(ex) && IsRunCancellation(ex, cancellationToken))
            {
                cancellation ??= ex;
            }
            catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                (failures ??= new List<Exception>()).Add(ex);
            }
        }

        // A hook that cancels the run and returns normally throws nothing, so it is detected here.
        if (cancellation is null && !cancelledBefore && cancellationToken.IsCancellationRequested)
        {
            cancellation = new OperationCanceledException(cancellationToken);
        }

        return (failures, cancellation);
    }

    // A list that does not partition the hooks exactly counts as one level: running every [After] hook
    // cannot leave a resource unreleased.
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

    private static int LevelCount(IReadOnlyList<LifecycleLevel> levels) => levels.Count == 0 ? 1 : levels.Count;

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

    private static Task ReportAttemptOutcomeAsync(
        TestCaseDescriptor testCase,
        ITestExecutionSink sink,
        AttemptResult result,
        TestOutputCapture testOutput,
        ITestContext currentContext,
        AttemptBudget budget,
        TestExecutionTimer timer,
        CancellationToken cancellationToken)
    {
        if (result.Outcome == AttemptOutcome.TimedOut)
        {
            AppendAttemptSummary(testOutput, budget);
        }

        return result.Outcome switch
        {
            AttemptOutcome.Passed => sink.ReportPassedAsync(testCase, timer.Capture(testOutput, currentContext)),
            AttemptOutcome.TimedOut => ReportFinalExceptionAsync(testCase, sink, result.Exception!, cancellationToken, timer.Capture(testOutput, currentContext), forceError: true),
            AttemptOutcome.Skipped => sink.ReportSkippedAsync(testCase.WithSkipReason(result.Exception!.Message), timer.Capture(testOutput, currentContext)),
            _ => Task.CompletedTask
        };
    }

    // A skip whose cleanup failed becomes a failure, because a skip report carries only its reason.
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

    internal static async Task ReportFinalExceptionAsync(
        TestCaseDescriptor testCase,
        ITestExecutionSink sink,
        Exception exception,
        CancellationToken cancellationToken,
        TestResultDetails details = default,
        bool forceError = false)
    {
        try
        {
            var report = !forceError && exception is AssertionFailedException assertion
                ? sink.ReportFailedAsync(testCase, assertion, details)
                : sink.ReportErrorAsync(testCase, exception, details);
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

    private readonly struct SkipCheckResult
    {
        public bool ShouldReturn { get; init; }

        public static SkipCheckResult Skip => new() { ShouldReturn = true };
        public static SkipCheckResult Continue => new() { ShouldReturn = false };
    }

    private readonly struct AttemptResult
    {
        public AttemptOutcome Outcome { get; init; }

        public Exception? Exception { get; init; }

        public bool IsTerminal => Outcome != AttemptOutcome.Retriable;

        public static AttemptResult Passed => new() { Outcome = AttemptOutcome.Passed };

        public static AttemptResult Skipped(TestSkippedException ex) => new() { Outcome = AttemptOutcome.Skipped, Exception = ex };

        public static AttemptResult TimedOut(TestTimeoutException ex) => new() { Outcome = AttemptOutcome.TimedOut, Exception = ex };

        public static AttemptResult Reported => new() { Outcome = AttemptOutcome.Reported };

        public static AttemptResult Retriable(Exception ex) => new() { Outcome = AttemptOutcome.Retriable, Exception = ex };
    }

    private enum AttemptOutcome
    {
        Passed,

        Skipped,

        TimedOut,

        Reported,

        Retriable
    }

    private async Task EnsureClassSetupAsync(TestCaseDescriptor testCase, CancellationToken cancellationToken)
    {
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

        await context.SetupLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!context.SetupExecuted)
            {
                try
                {
                    // GetOrAdd can run several factories. Only the owner of the setup lock creates the fixture.
                    context.Instance = context.Lifecycle.ClassInstanceFactory is { } create
                        ? create(NullTestOutput.Instance, NullTestContext.Instance)
                        : TestInstanceActivator.Create(context.RepresentativeTest, NullTestOutput.Instance, NullTestContext.Instance);
                    var before = context.Lifecycle.BeforeClassMethods;
                    var levels = EffectiveLevels(
                        context.Lifecycle.ClassLevels, before.Count, context.Lifecycle.AfterClassMethods.Count);
                    var index = 0;
                    for (var level = 0; level < LevelCount(levels); level++)
                    {
                        // Published before the hooks run, so cleanup can unwind a setup that failed. It only rises, because
                        // another test can start the setup over after a cancelled one.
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
                    context.SkipReason = ex.Message;
                }
                catch (Exception ex) when (
                    !ExceptionHelper.IsCriticalFailure(ex) &&
                    !(ex is OperationCanceledException cancellation && IsRunCancellation(cancellation, cancellationToken)))
                {
                    // Recorded, so a broken fixture fails its own class and not the whole run.
                    context.SetupFailure = ex;
                }

                Volatile.Write(ref context.SetupExecuted, true);
            }
        }
        finally
        {
            context.SetupLock.Release();
        }
    }

    private async Task<(OperationCanceledException? Cancellation, List<Exception> Failures)> CleanupClassInstancesAsync(
        ITestExecutionSink sink, CancellationToken cancellationToken)
    {
        OperationCanceledException? cancellation = null;

        // Reported after all cleanup, so a sink failure cannot stop the remaining disposal.
        var reports = new List<(TestCaseDescriptor Test, Exception Error)>();

        foreach (var kvp in _classContexts)
        {
            var context = kvp.Value;
            if (context.Instance is null && Volatile.Read(ref context.EnteredLevels) == 0)
            {
                context.SetupLock.Dispose();
                continue;
            }

            // A class whose base setup failed never ran the derived one, so that teardown must not run.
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
                await DisposeHelper.DisposeAsync(context.Instance).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                // Disposal gets no run token, so its OperationCanceledException is never run cancellation.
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

        // A sink failure is collected, or the teardown failure it should have reported would be lost.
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

                reportFailures.Add(new AggregateException(
                    $"Failed to report class cleanup error for '{test.Id.Value}'.", error, ex));
            }
        }

        return (cancellation, reportFailures);
    }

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

    private sealed class ClassExecutionContext
    {
        public object? Instance { get; set; }
        public LifecycleInfo Lifecycle { get; init; } = null!;
        public TestCaseDescriptor RepresentativeTest { get; init; } = null!;
        public bool SetupExecuted;
        public string? SkipReason { get; set; }

        // Written before SetupExecuted is published, so a reader that sees the flag sees this too.
        public Exception? SetupFailure { get; set; }
        public SemaphoreSlim SetupLock { get; init; } = null!;

        public int EnteredLevels;
    }

    private sealed class OutcomeTrackingSink : ITestExecutionSink
    {
        private readonly ITestExecutionSink _inner;
        private readonly ParallelScheduler _scheduler;

        public OutcomeTrackingSink(ITestExecutionSink inner, ParallelScheduler scheduler)
        {
            _inner = inner;
            _scheduler = scheduler;
        }

        public Task ReportPassedAsync(TestCaseDescriptor test, TestResultDetails details = default)
        {
            _scheduler.ReportOutcome(test.Id, TestOutcome.Passed);
            return _inner.ReportPassedAsync(test, details);
        }

        public Task ReportFailedAsync(TestCaseDescriptor test, AssertionFailedException ex, TestResultDetails details = default)
        {
            _scheduler.ReportOutcome(test.Id, TestOutcome.Failed);
            return _inner.ReportFailedAsync(test, ex, details);
        }

        public Task ReportErrorAsync(TestCaseDescriptor test, Exception ex, TestResultDetails details = default)
        {
            _scheduler.ReportOutcome(test.Id, TestOutcome.Error);
            return _inner.ReportErrorAsync(test, ex, details);
        }

        public Task ReportSkippedAsync(TestCaseDescriptor test, TestResultDetails details = default)
        {
            _scheduler.ReportOutcome(test.Id, TestOutcome.Skipped);
            return _inner.ReportSkippedAsync(test, details);
        }
    }
}
