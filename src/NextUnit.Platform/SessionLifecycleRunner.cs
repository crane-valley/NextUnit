using System.Runtime.ExceptionServices;
using NextUnit.Internal;

namespace NextUnit.Platform;

internal sealed class SessionLifecycleRunner
{
    private readonly AsyncOnceGate _setupGate = new();
    private readonly List<LifecycleMethodDelegate> _beforeMethods = new();
    private readonly List<LifecycleMethodDelegate> _afterMethods = new();
    private readonly Func<ValueTask> _disposeSharedInstances;
    private int _teardownClaimed;
    private const int SetupActive = 1;
    private const int SetupUnwound = 2;
    private int _setupState;
    private string? _skipReason;
    private Exception? _setupFailure;
    private Exception? _rollbackFailure;

    public Exception? SetupFailure => Volatile.Read(ref _setupFailure);

    // A failed rollback also closes the retry path, even when the opening request was canceled.
    public bool HasFinalSetupOutcome => _setupGate.HasCompleted || HasRollbackFailure;

    public bool HasRollbackFailure => Volatile.Read(ref _rollbackFailure) is not null;

    public SessionLifecycleRunner(Func<ValueTask>? disposeSharedInstances = null) =>
        _disposeSharedInstances = disposeSharedInstances ?? (() => ValueTask.CompletedTask);

    public string? SkipReason => Volatile.Read(ref _skipReason);

    public void AddMethods(
        IReadOnlyList<LifecycleMethodDelegate>? beforeMethods,
        IReadOnlyList<LifecycleMethodDelegate>? afterMethods)
    {
        if (beforeMethods is not null)
        {
            _beforeMethods.AddRange(beforeMethods);
        }

        if (afterMethods is not null)
        {
            _afterMethods.AddRange(afterMethods);
        }
    }

    public void ThrowIfSessionClosed()
    {
        if (Volatile.Read(ref _teardownClaimed) != 0)
        {
            throw new InvalidOperationException(
                "This SessionLifecycleRunner already tore its session down. One instance serves a " +
                "single test session, whose [After(Session)] hooks have run and whose session-shared " +
                "data source instances are disposed; a second session needs a new instance.");
        }
    }

    public async Task<string?> RunSetupOnceAsync(CancellationToken cancellationToken)
    {
        // Outside the try: a host that reuses a spent instance is not a failing setup hook.
        ThrowIfSessionClosed();

        try
        {
            await _setupGate.RunOnceAsync(ExecuteSetupAsync, cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex) when (!IsRunCancellation(ex, cancellationToken) && !ExceptionHelper.IsCriticalFailure(ex))
        {
            // Caught outside the gate, so the gate still sees a throw and lets a later caller retry.
            var failure = RunCancellationClassifier.ToFailure(
                ex,
                "A session setup method threw OperationCanceledException that does not represent run cancellation.");

            return $"Session setup failed: {Diagnostics.Describe(failure)}";
        }
    }

    // Without setup there is nothing to tear down, so [After(Session)] is skipped.
    public async Task<string?> RunTeardownAsync(CancellationToken cancellationToken)
    {
        // Never released: a teardown that failed or was cancelled still ended the session.
        if (Interlocked.CompareExchange(ref _teardownClaimed, 1, 0) != 0)
        {
            throw new InvalidOperationException(
                "Session teardown has already run on this SessionLifecycleRunner instance. One " +
                "instance serves a single test session, so running the [After(Session)] hooks again " +
                "would tear down a session that is already closed; a second session needs a new " +
                "instance.");
        }

        var (failures, cancellation) = await CleanUpAsync(cancellationToken, closing: true).ConfigureAwait(false);
        if (Volatile.Read(ref _rollbackFailure) is AggregateException rollbackFailure)
        {
            failures.Insert(0, rollbackFailure);
        }

        if (cancellation is null && cancellationToken.IsCancellationRequested)
        {
            cancellation = new OperationCanceledException(cancellationToken);
        }

        if (failures.Count == 0)
        {
            if (cancellation is not null)
            {
                ExceptionDispatchInfo.Capture(cancellation).Throw();
            }

            return null;
        }

        Exception error = failures.Count == 1
            ? failures[0]
            : new AggregateException("One or more session teardown methods failed.", failures);

        // Adapters swallow cancellation, so rethrowing it would lose the hook failure.
        return cancellation is null
            ? $"Session teardown failed: {Diagnostics.Describe(error)}"
            : $"The test run was cancelled and session teardown failed: {Diagnostics.Describe(error)}";
    }

    private async Task<(List<Exception> Failures, OperationCanceledException? Cancellation)> CleanUpAsync(
        CancellationToken cancellationToken, bool closing)
    {
        OperationCanceledException? cancellation = null;
        var failures = new List<Exception>();

        var prior = Interlocked.Exchange(ref _setupState, SetupUnwound);
        if (prior == SetupActive)
        {
            for (var i = _afterMethods.Count - 1; i >= 0; i--)
            {
                var afterMethod = _afterMethods[i];

                await RunGuardedAsync(
                    () => afterMethod(null!, cancellationToken),
                    "A session teardown method threw OperationCanceledException that does not represent run cancellation.")
                    .ConfigureAwait(false);
            }
        }
        else if (closing && prior == 0)
        {
            ReportSkippedTeardown();
        }

        // A retry still needs the rows discovered before setup. Only session close owns the store.
        if (closing)
        {
            await RunGuardedAsync(
                () => _disposeSharedInstances().AsTask(),
                "Disposing a shared data source instance threw OperationCanceledException that does not represent run cancellation.")
                .ConfigureAwait(false);
        }
        return (failures, cancellation);

        async Task RunGuardedAsync(Func<Task> operation, string cancellationMessage)
        {
            try
            {
                await ExceptionHelper.ObserveAsync(operation()).ConfigureAwait(false);
            }
            // Cancellation is classified first, so it must not hide a critical exception that it carries.
            catch (OperationCanceledException ex) when (
                !ExceptionHelper.IsCriticalFailure(ex)
                && RunCancellationClassifier.IsRunCancellation(ex, cancellationToken))
            {
                // Held, so the remaining hooks still release their resources.
                cancellation ??= ex;
            }
            catch (OperationCanceledException ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                failures.Add(RunCancellationClassifier.ToFailure(ex, cancellationMessage));
            }
            catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                failures.Add(ex);
            }
        }
    }

    private void ReportSkippedTeardown()
    {
        if (_afterMethods.Count == 0)
        {
            return;
        }

        Diagnostics.SafeWriteError(
            $"[NextUnit] Skipped {_afterMethods.Count} [After(LifecycleScope.Session)] hook(s) because " +
            "session setup never ran; a run whose filter selects no test never reaches it.");
    }

    public async Task<bool> TryReportSessionSkipAsync(
        IReadOnlyList<TestCaseDescriptor> testCases,
        ITestExecutionSink sink,
        CancellationToken cancellationToken)
    {
        var skipReason = SkipReason;
        if (skipReason is null)
        {
            return false;
        }

        foreach (var testCase in testCases)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await sink.ReportSkippedAsync(testCase.WithSkipReason(skipReason)).ConfigureAwait(false);
        }

        // The last report can cancel the run and return normally, and no further iteration would notice it.
        cancellationToken.ThrowIfCancellationRequested();

        return true;
    }

    private static bool IsRunCancellation(Exception exception, CancellationToken cancellationToken) =>
        exception is OperationCanceledException canceled
        && RunCancellationClassifier.IsRunCancellation(canceled, cancellationToken);

    private async Task ExecuteSetupAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _rollbackFailure) is { } rollbackFailure)
        {
            ExceptionDispatchInfo.Capture(rollbackFailure).Throw();
        }

        // The gate reopens after failure or cancellation, so each entered setup is unwound exactly once.
        if (Volatile.Read(ref _setupState) == SetupActive)
        {
            var (failures, cancellation) = await CleanUpAsync(cancellationToken, closing: false).ConfigureAwait(false);
            if (cancellation is not null)
            {
                if (failures.Count == 0)
                {
                    // A later run cannot assume the interrupted hook released its resources.
                    var interrupted = new InvalidOperationException("Cannot retry session setup after its cleanup was cancelled.", cancellation);
                    Volatile.Write(ref _rollbackFailure, interrupted);
                    Volatile.Write(ref _setupFailure, interrupted);
                    ExceptionDispatchInfo.Capture(cancellation).Throw();
                }
                failures.Add(cancellation);
            }
            if (failures.Count > 0)
            {
                if (SetupFailure is { } original)
                {
                    failures.Insert(0, original);
                }
                var error = new AggregateException("Failed to clean up the previous session setup.", failures);
                Volatile.Write(ref _rollbackFailure, error);
                Volatile.Write(ref _setupFailure, error);
                throw error;
            }
            cancellationToken.ThrowIfCancellationRequested();
        }

        Volatile.Write(ref _setupState, SetupActive);

        try
        {
            foreach (var beforeMethod in _beforeMethods)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await ExceptionHelper.ObserveAsync(beforeMethod(null!, cancellationToken)).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
        // A skip can carry a critical exception as its inner exception.
        catch (TestSkippedException ex) when (!ExceptionHelper.IsCriticalFailure(ex))
        {
            // Swallowed inside the gate, so it records setup as done and no later caller runs the hooks again.
            Volatile.Write(ref _skipReason, ex.Message);
        }
        catch (Exception ex) when (!IsRunCancellation(ex, cancellationToken) && !ExceptionHelper.IsCriticalFailure(ex))
        {
            // Recorded inside the gate, so an earlier caller cannot overwrite the outcome of a later retry.
            Volatile.Write(ref _setupFailure, RunCancellationClassifier.ToFailure(ex,
                "A session setup method threw OperationCanceledException that does not represent run cancellation."));
            throw;
        }

        Volatile.Write(ref _setupFailure, null);
    }
}
