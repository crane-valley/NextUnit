using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

public sealed class AttemptCancellationTests
{
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(10);

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class Instance(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }

    private static TestCaseDescriptor Case(TestMethodDelegate method, Action dispose, int? timeout = null) => new()
    {
        Id = new("Suite.Case"),
        TestClassFactory = (_, _) => new Instance(dispose),
        TestMethod = method,
        TimeoutMs = timeout,
        Parallel = new ParallelInfo { ParallelLimit = 1 }
    };

    [Test]
    public async Task ThrowingTimeoutCallback_ReportsBothFailuresAsync()
    {
        var sink = new RecordingSink();
        var test = Case(async (_, token) =>
        {
            token.Register(() => throw new InvalidOperationException("Callback failed"));
            await Task.Delay(_limit, token);
        }, () => { }, 200);
        await new TestExecutionEngine().RunAsync([test], sink, default).WaitAsync(_limit);
        var failure = Assert.Single(sink.Errors).Exception;
        Assert.Contains("Callback failed", failure.ToString());
        Assert.Contains(nameof(TestTimeoutException), failure.ToString());
    }

    [Test]
    public async Task InlineTimerContinuation_DoesNotDisposeInsideCallbackAsync()
    {
        var completion = new TaskCompletionSource();
        var inside = false;
        var disposedInside = false;
        var test = Case((_, token) =>
        {
            token.Register(() =>
            {
                inside = true;
                completion.SetResult();
                inside = false;
            });
            return completion.Task;
        }, () => disposedInside = inside, 200);
        var sink = new RecordingSink();
        await new TestExecutionEngine().RunAsync([test], sink, default).WaitAsync(_limit);
        Assert.Single(sink.Errors);
        Assert.False(disposedInside);
    }

    [Test]
    public async Task RunCancellation_WaitsForCallbacksBeforeDisposalAsync()
    {
        foreach (var timeout in new int?[] { null, 30000 })
        {
            var ready = Signal();
            var entered = Signal();
            var resume = Signal();
            var bodyFinished = Signal();
            var exited = Signal();
            var disposedEarly = false;
            using var run = new CancellationTokenSource();
            var test = Case(async (_, token) =>
            {
                token.Register(() =>
                {
                    entered.TrySetResult();
                    resume.Task.WaitAsync(_limit).GetAwaiter().GetResult();
                    exited.TrySetResult();
                });
                ready.SetResult();
                await entered.Task.WaitAsync(_limit);
                bodyFinished.SetResult();
                token.ThrowIfCancellationRequested();
            }, () => disposedEarly = !exited.Task.IsCompleted, timeout);

            var execution = new TestExecutionEngine().RunAsync([test], new RecordingSink(), run.Token);
            await ready.Task.WaitAsync(_limit);
            var cancel = run.CancelAsync();
            try
            {
                await bodyFinished.Task.WaitAsync(_limit);
                Assert.False(execution.IsCompleted);
            }
            finally
            {
                resume.TrySetResult();
            }
            await cancel.WaitAsync(_limit);
            await Assert.ThrowsAsync<OperationCanceledException>(() => execution.WaitAsync(_limit));
            Assert.False(disposedEarly);
        }
    }

    [Test]
    public async Task AsyncDisposal_ObservesRunCancellationWithoutRestartingBodyCallbacksAsync()
    {
        foreach (var timeout in new int?[] { null, 30000 })
        {
            using var run = new CancellationTokenSource();
            var entered = Signal();
            var callbackRan = false;
            var instance = new WaitingDisposer(entered);
            var test = new TestCaseDescriptor
            {
                Id = new("Suite.Dispose"),
                TestClassFactory = (_, _) => instance,
                Parallel = new ParallelInfo { ParallelLimit = 1 },
                TimeoutMs = timeout,
                TestMethod = (_, token) =>
                {
                    token.Register(() => callbackRan = true);
                    return Task.CompletedTask;
                }
            };
            var sink = new RecordingSink();
            var execution = new TestExecutionEngine().RunAsync([test], sink, run.Token);
            await entered.Task.WaitAsync(_limit);
            await run.CancelAsync();
            await Assert.ThrowsAsync<OperationCanceledException>(() => execution.WaitAsync(_limit));
            Assert.True(instance.Cancelled);
            Assert.False(callbackRan);
            Assert.Empty(sink.Passed);
            Assert.Empty(sink.Errors);
        }
    }

    private sealed class WaitingDisposer(TaskCompletionSource entered) : IAsyncDisposable
    {
        public bool Cancelled { get; private set; }

        public async ValueTask DisposeAsync()
        {
            var token = Core.TestContext.Current!.CancellationToken;
            entered.SetResult();
            try
            {
                await Task.Delay(_limit, token);
            }
            finally
            {
                Cancelled = token.IsCancellationRequested;
            }
        }
    }

    [Test]
    public async Task DisposalCancellation_SuppressesPassAsync()
    {
        using var run = new CancellationTokenSource();
        var test = Case((_, _) => Task.CompletedTask, run.Cancel);
        var sink = new RecordingSink();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            new TestExecutionEngine().RunAsync([test], sink, run.Token));
        Assert.Empty(sink.Passed);
    }

    [Test]
    public async Task WrappedCriticalFailure_IsNeverRetriedAsync()
    {
        var calls = 0;
        var test = TestCaseDescriptorBuilder.For<object>("critical").Serial().WithRetry(2)
            .WithMethod((_, _) =>
            {
                calls++;
                throw new OperationCanceledException("cancel", new OutOfMemoryException("synthetic"));
            }).Build();
        var error = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            new TestExecutionEngine().RunAsync([test], new RecordingSink(), default));
        Assert.True(error.InnerException is OutOfMemoryException);
        Assert.Equal(1, calls);
    }

    [Test]
    public async Task CancelledSetup_DoesNotEnterAnotherHookOrBodyAsync()
    {
        foreach (var level in new[] { "assembly", "class", "test", "constructor" })
        {
            using var run = new CancellationTokenSource();
            var calls = 0;
            LifecycleMethodDelegate[] before =
            [
                (_, _) => { run.Cancel(); return Task.CompletedTask; },
                (_, _) => { calls++; return Task.CompletedTask; }
            ];
            var engine = new TestExecutionEngine();
            if (level == "assembly")
            {
                engine.SetGlobalAssemblyLifecycle(before, null);
            }

            var test = new TestCaseDescriptor
            {
                Id = new("Suite.Cancel"),
                TestClassFactory = (_, _) =>
                {
                    if (level == "constructor")
                    {
                        run.Cancel();
                    }
                    return new object();
                },
                TestMethod = (_, _) => { calls++; return Task.CompletedTask; },
                Lifecycle = new LifecycleInfo
                {
                    BeforeClassMethods = level == "class" ? before : [],
                    BeforeTestMethods = level == "test" ? before : []
                }
            };
            var sink = new RecordingSink();
            await Assert.ThrowsAsync<OperationCanceledException>(() => engine.RunAsync([test], sink, run.Token));
            Assert.Equal(0, calls);
            Assert.Empty(sink.Passed);
        }
    }
}
