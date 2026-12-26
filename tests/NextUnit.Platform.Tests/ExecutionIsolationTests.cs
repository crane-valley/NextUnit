using NextUnit.Core;
using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

public sealed class ExecutionIsolationTests
{
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(10);

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static TestCaseDescriptor Case(string id) =>
        TestCaseDescriptorBuilder.For<object>(id)
            .WithParallel(new ParallelInfo { ParallelLimit = 2 })
            .WithMethod(static (_, _) => Task.CompletedTask).Build();

    [Test]
    public async Task RepeatedAndRetriedCases_UseFreshArgumentArraysAsync()
    {
        var changed = Signal();
        var observed = new int[2];
        var descriptor = new TestDataDescriptor
        {
            BaseId = "Suite.Run",
            MethodName = "Run",
            DataSourceProvider = static () => new[] { 42 },
            RepeatCount = 2,
            Retry = new RetryInfo { Count = 2 },
            Parallel = new ParallelInfo { ParallelLimit = 2 },
            TestClassFactory = static (_, _) => new object(),
            TestMethodWithArguments = async (_, args, _) =>
            {
                var context = TestContext.Current!;
                var index = context.RepeatIndex!.Value;
                if (index == 0 && context.RetryAttempt == 1)
                {
                    context.Arguments![0] = 99;
                    changed.SetResult();
                    throw new InvalidOperationException("Retry");
                }
                await changed.Task.WaitAsync(_limit);
                observed[index] = (int)args[0]!;
            }
        };
        var sink = new RecordingSink();
        await new TestExecutionEngine().RunAsync(TestDataExpander.ExpandSingle(descriptor), sink, default);
        Assert.Equal(2, sink.Passed.Count);
        Assert.Equal(new[] { 42, 42 }, observed);
    }

    [Test]
    public async Task ReusedRowBuffer_IsCapturedBeforeNextMoveAsync()
    {
        static async IAsyncEnumerable<object?> Rows()
        {
            var buffer = new object?[] { 1 };
            yield return buffer;
            await Task.Yield();
            buffer[0] = 2;
            yield return buffer;
        }

        var descriptor = new TestDataDescriptor
        {
            BaseId = "Suite.Run",
            MethodName = "Run",
            AsyncDataSourceProvider = static _ => Rows(),
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask
        };
        var rows = await TestDataExpander.ExpandAsync([descriptor], default);
        Assert.Equal(1, rows[0].Arguments![0]);
        Assert.Equal(2, rows[1].Arguments![0]);
    }

    [Test]
    public async Task ParallelReporting_PreservesBothWorkerFailuresAsync()
    {
        var ready = Signal();
        var count = 0;
        var sink = new CallbackSink(async test =>
        {
            if (Interlocked.Increment(ref count) == 2)
            {
                ready.SetResult();
            }
            await ready.Task.WaitAsync(_limit);
            throw new InvalidOperationException(test.Id.Value);
        });

        var failure = await Assert.ThrowsAsync<AggregateException>(() =>
            new TestExecutionEngine().RunAsync([Case("a"), Case("b")], sink, default));
        Assert.Equivalent(new[] { "a", "b" }, failure.InnerExceptions.Select(ex => ex.Message));
    }

    [Test]
    public async Task Cancellation_DoesNotEraseConcurrentReportingFailureAsync()
    {
        using var cts = new CancellationTokenSource();
        var sink = new CallbackSink(_ =>
        {
            cts.Cancel();
            throw new InvalidOperationException("publication");
        });
        var failure = await Assert.ThrowsAsync<AggregateException>(() =>
            new TestExecutionEngine().RunAsync([Case("a")], sink, cts.Token));
        Assert.True(failure.InnerExceptions.Any(ex => ex is OperationCanceledException));
        Assert.True(failure.InnerExceptions.Any(ex => ex.Message == "publication"));
    }

    [Test]
    public async Task DuplicateIds_AreRejectedBeforeSetupEvenOnACancelledRunAsync()
    {
        var engine = new TestExecutionEngine();
        var entered = false;
        engine.SetGlobalAssemblyLifecycle([(_, _) =>
        {
            entered = true;
            return Task.CompletedTask;
        }], null);

        var duplicates = new[] { Case("same"), Case("same") };
        var expected = Assert.Throws<ArgumentException>(() => DependencyGraph.Build(duplicates));
        foreach (var token in new[] { CancellationToken.None, new CancellationToken(true) })
        {
            var actual = await Assert.ThrowsAsync<ArgumentException>(() => engine.RunAsync(duplicates, new RecordingSink(), token));
            Assert.Equal(expected.Message, actual.Message);
            Assert.False(entered);
        }
        await engine.RunAsync([Case("valid")], new RecordingSink(), default);
        Assert.True(entered);
    }

    [Test]
    public async Task PreCancelledAssembly_DoesNotTearDownAnUnenteredScopeAsync()
    {
        var hooks = 0;
        Task Count(object instance, CancellationToken token)
        {
            hooks++;
            return Task.CompletedTask;
        }
        var engine = new TestExecutionEngine();
        engine.SetGlobalAssemblyLifecycle([Count], [Count]);
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            engine.RunAsync([Case("a")], new RecordingSink(), new CancellationToken(true)));
        Assert.Equal(0, hooks);
        await engine.RunAsync([Case("a")], new RecordingSink(), default);
        Assert.Equal(2, hooks);
    }

    [Test]
    public async Task SkipBatch_StopsAfterCancellationAsync()
    {
        using var cts = new CancellationTokenSource();
        var root = new TestCaseId("root");
        var count = 0;
        var sink = new CallbackSink(test =>
        {
            if (test.Id != root)
            {
                count++;
                cts.Cancel();
            }
            return Task.CompletedTask;
        });
        var tests = Enumerable.Range(0, 5).Select(index => new TestCaseDescriptor
        {
            Id = new TestCaseId($"Test{index}"),
            Dependencies = [root],
            DependencyInfos = [new DependencyInfo { DependsOnId = root }]
        }).Prepend(new TestCaseDescriptor { Id = root, IsSkipped = true });
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            new TestExecutionEngine().RunAsync(tests, sink, cts.Token));
        Assert.Equal(1, count);
    }

    [Test]
    public async Task ChildWork_CannotSeeACompletedAttemptAsync()
    {
        var resume = Signal();
        Task<ITestContext?>? child = null;
        var test = TestCaseDescriptorBuilder.For<object>("parent").WithMethod((_, _) =>
        {
            child = Task.Run(async () =>
            {
                await resume.Task.WaitAsync(_limit);
                return TestContext.Current;
            });
            return Task.CompletedTask;
        }).Build();
        await new TestExecutionEngine().RunAsync([test], new RecordingSink(), default);
        resume.SetResult();
        Assert.Null(await child!);
    }

    [Test]
    public void Output_FormatsOutsideTheBufferLock()
    {
        foreach (var limit in new[] { int.MaxValue, 64 })
        {
            var output = TestOutputCapture.Create(limit);
            output.WriteLine("{0}", new NestedWriter(output));
            Assert.Equal($"child{Environment.NewLine}parent{Environment.NewLine}", output.GetOutput());
        }
    }

    private sealed class NestedWriter(TestOutputCapture output)
    {
        public override string ToString()
        {
            Task.Run(() => output.WriteLine("child")).WaitAsync(_limit).GetAwaiter().GetResult();
            return "parent";
        }
    }

    [Test]
    public async Task CompletedTest_DoesNotTimeOutDuringReportingAsync()
    {
        var canceled = Signal();
        var test = TestCaseDescriptorBuilder.For<object>("fast").WithTimeout(500).WithMethod((_, token) =>
        {
            token.Register(() => canceled.TrySetResult());
            return Task.CompletedTask;
        }).Build();
        var sink = new CallbackSink(async _ => await Task.WhenAny(canceled.Task, Task.Delay(750)));
        await new TestExecutionEngine().RunAsync([test], sink, default);
        Assert.False(canceled.Task.IsCompleted);
    }

    [Test]
    public void EagerExpansion_StopsBeforeReadingAnotherRow()
    {
        using var cts = new CancellationTokenSource();
        IEnumerable<int> Source()
        {
            cts.Cancel();
            yield return 42;
            throw new InvalidOperationException("Unexpected second move");
        }
        var descriptor = new TestDataDescriptor
        {
            DataSourceProvider = () => Source(),
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask
        };
        Assert.Throws<OperationCanceledException>(() => TestDataExpander.ExpandSingle(descriptor, cts.Token).ToArray());
    }

    [Test]
    public void SynchronousStoreCleanup_StartsAsyncDisposalOutsideTheBlockedContext()
    {
        var store = new SharedInstanceStore();
        var resource = new AsyncResource();
        store.GetOrCreate(typeof(AsyncResource), SharedType.PerSession, null, typeof(object), () => resource);
        var previous = SynchronizationContext.Current;
        var blocked = new SynchronizationContext();
        try
        {
            SynchronizationContext.SetSynchronizationContext(blocked);
            store.DisposeAll();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
        Assert.True(resource.Disposed);
        Assert.False(ReferenceEquals(blocked, resource.Context));
    }

    private sealed class AsyncResource : IAsyncDisposable
    {
        public SynchronizationContext? Context { get; private set; }
        public bool Disposed { get; private set; }

        public async ValueTask DisposeAsync()
        {
            Context = SynchronizationContext.Current;
            await Task.Yield();
            Disposed = true;
        }
    }

    [Test]
    public async Task ParallelCancellation_PreservesCriticalWorkerFailureAsync()
    {
        using var cts = new CancellationTokenSource();
        var test = TestCaseDescriptorBuilder.For<object>("critical")
            .WithParallel(new ParallelInfo { ParallelLimit = 2 })
            .WithMethod((_, _) =>
            {
                cts.Cancel();
                throw new OutOfMemoryException("synthetic");
            }).Build();
        await Assert.ThrowsAsync<OutOfMemoryException>(() =>
            new TestExecutionEngine().RunAsync([test], new RecordingSink(), cts.Token));
    }

    private sealed class CallbackSink(Func<TestCaseDescriptor, Task> report) : ITestExecutionSink
    {
        public Task ReportPassedAsync(TestCaseDescriptor test, TestResultDetails details = default) => report(test);
        public Task ReportSkippedAsync(TestCaseDescriptor test, TestResultDetails details = default) => report(test);
        public Task ReportFailedAsync(TestCaseDescriptor test, AssertionFailedException ex, TestResultDetails details = default) => report(test);
        public Task ReportErrorAsync(TestCaseDescriptor test, Exception ex, TestResultDetails details = default) => report(test);
    }
}
