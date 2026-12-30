using Microsoft.Testing.Platform.TestHost;
using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

public sealed class SessionLifecycleRunnerTests
{
    [Test]
    public async Task RunSetupOnceAsync_SucceedsWhenNoHookThrowsAsync()
    {
        var runner = new SessionLifecycleRunner();
        var calls = 0;
        runner.AddMethods([(_, _) => { calls++; return Task.CompletedTask; }], null);

        var error = await runner.RunSetupOnceAsync(CancellationToken.None);

        Assert.Null(error);
        Assert.Null(runner.SkipReason);
        Assert.Equal(1, calls);
    }

    [Test]
    public async Task RunSetupOnceAsync_RecordsSkipReasonAndKeepsSessionSuccessfulAsync()
    {
        var runner = new SessionLifecycleRunner();
        runner.AddMethods([(_, _) => throw new TestSkippedException("no database available")], null);

        var error = await runner.RunSetupOnceAsync(CancellationToken.None);

        Assert.Null(error);
        Assert.Equal("no database available", runner.SkipReason);
    }

    [Test]
    public async Task RunSetupOnceAsync_DoesNotRerunHooksAfterASkipAsync()
    {
        var runner = new SessionLifecycleRunner();
        var calls = 0;
        runner.AddMethods(
            [(_, _) =>
            {
                calls++;
                throw new TestSkippedException("no database available");
            }],
            null);

        await runner.RunSetupOnceAsync(CancellationToken.None);
        await runner.RunSetupOnceAsync(CancellationToken.None);

        Assert.Equal(1, calls);
    }

    [Test]
    public async Task RunSetupOnceAsync_ReportsAFailingHookInsteadOfThrowingAsync()
    {
        var runner = new SessionLifecycleRunner();
        runner.AddMethods([(_, _) => throw new InvalidOperationException("session setup boom")], null);

        var error = await runner.RunSetupOnceAsync(CancellationToken.None);

        Assert.NotNull(error);
        Assert.Contains("session setup boom", error!);
        Assert.Null(runner.SkipReason);
    }

    [Test]
    public async Task RunSetupOnceAsync_StopsAtTheFirstFailingHookAsync()
    {
        var runner = new SessionLifecycleRunner();
        var secondCalled = false;
        runner.AddMethods(
            [
                (_, _) => throw new InvalidOperationException("session setup boom"),
                (_, _) => { secondCalled = true; return Task.CompletedTask; }
            ],
            null);

        var error = await runner.RunSetupOnceAsync(CancellationToken.None);

        Assert.NotNull(error);
        Assert.False(secondCalled);
    }

    [Test]
    public async Task RunSetupOnceAsync_RetriesAfterAFailingHookAsync()
    {
        var runner = new SessionLifecycleRunner();
        var calls = 0;
        runner.AddMethods(
            [(_, _) =>
            {
                calls++;
                return calls == 1
                    ? throw new InvalidOperationException("session setup boom")
                    : Task.CompletedTask;
            }],
            null);

        Assert.NotNull(await runner.RunSetupOnceAsync(CancellationToken.None));
        Assert.Null(await runner.RunSetupOnceAsync(CancellationToken.None));
        Assert.Equal(2, calls);
    }

    [Test]
    public async Task RetryUnwindsPartialSetupWithoutClosingSharedSourcesAsync()
    {
        var events = new List<string>();
        var runner = new SessionLifecycleRunner(() => { events.Add("release"); return ValueTask.CompletedTask; });
        runner.AddMethods(
            [(_, _) =>
            {
                events.Add("acquire");
                return events.Count == 1 ? throw new InvalidOperationException("setup") : Task.CompletedTask;
            }],
            [
                (_, _) => { events.Add("first"); return Task.CompletedTask; },
                (_, _) => { events.Add("last"); return Task.CompletedTask; }
            ]);

        Assert.NotNull(await runner.RunSetupOnceAsync(default));
        Assert.Null(await runner.RunSetupOnceAsync(default));
        Assert.Equal("acquire,last,first,acquire", string.Join(",", events));
        Assert.Null(await runner.RunTeardownAsync(default));
        Assert.Equal("acquire,last,first,acquire,last,first,release", string.Join(",", events));
    }

    [Test]
    public async Task FailedRollbackBlocksFurtherSetupAndStillClosesTheStoreAsync()
    {
        var before = 0;
        var after = 0;
        var disposed = 0;
        var runner = new SessionLifecycleRunner(() => { disposed++; return ValueTask.CompletedTask; });
        runner.AddMethods(
            [(_, _) => { before++; throw new InvalidOperationException("acquire failed"); }],
            [(_, _) => { after++; throw new InvalidOperationException("release failed"); }]);

        Assert.NotNull(await runner.RunSetupOnceAsync(default));
        for (var i = 0; i < 2; i++)
        {
            var failure = await runner.RunSetupOnceAsync(default);
            Assert.Contains("acquire failed", failure!);
            Assert.Contains("release failed", failure!);
        }
        Assert.NotNull(await runner.RunTeardownAsync(default));
        Assert.Equal(1, before);
        Assert.Equal(1, after);
        Assert.Equal(1, disposed);
    }

    [Test]
    [NotInParallel]
    [Arguments(true)]
    [Arguments(false)]
    public async Task CancellationDuringRollbackPreservesCancellationAndDoesNotRepeatHooksAsync(bool interrupted)
    {
        using var cts = new CancellationTokenSource();
        var after = 0;
        var disposed = 0;
        var runner = new SessionLifecycleRunner(() => { disposed++; return ValueTask.CompletedTask; });
        runner.AddMethods(
            [(_, _) => throw new InvalidOperationException("setup")],
            [
                (_, _) => { after++; return Task.CompletedTask; },
                (_, token) =>
                {
                    cts.Cancel();
                    if (interrupted)
                    {
                        token.ThrowIfCancellationRequested();
                    }
                    return Task.CompletedTask;
                }
            ]);

        Assert.NotNull(await runner.RunSetupOnceAsync(default));
        var cancelled = await Assert.ThrowsAsync<OperationCanceledException>(() => runner.RunSetupOnceAsync(cts.Token));
        Assert.Equal(cts.Token, cancelled.CancellationToken);
        if (interrupted)
        {
            Assert.Contains("cleanup was cancelled", (await runner.RunSetupOnceAsync(default))!);
        }

        using var captured = new StringWriter();
        var original = Console.Error;
        Console.SetError(captured);
        try
        {
            Assert.Null(await runner.RunTeardownAsync(default));
        }
        finally
        {
            Console.SetError(original);
        }

        Assert.False(captured.ToString().Contains("Skipped", StringComparison.Ordinal));
        Assert.Equal(1, after);
        Assert.Equal(1, disposed);
    }

    [Test]
    public async Task RunSetupOnceAsync_ReportsAHookOwnCancellationAsAFailureAsync()
    {
        var runner = new SessionLifecycleRunner();
        runner.AddMethods([(_, _) => throw new OperationCanceledException("hook gave up")], null);

        using var cts = new CancellationTokenSource();
        var error = await runner.RunSetupOnceAsync(cts.Token);

        Assert.NotNull(error);
        Assert.Contains("does not represent run cancellation", error!);
    }

    [Test]
    public async Task RunSetupOnceAsync_LetsGenuineRunCancellationPropagateAsync()
    {
        var runner = new SessionLifecycleRunner();
        using var cts = new CancellationTokenSource();
        runner.AddMethods(
            [(_, ct) =>
            {
                cts.Cancel();
                ct.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            }],
            null);

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => runner.RunSetupOnceAsync(cts.Token));
    }

    private static Task OpenSessionAsync(SessionLifecycleRunner runner) =>
        runner.RunSetupOnceAsync(CancellationToken.None);

    [Test]
    public async Task RunTeardownAsync_RunsHooksInReverseOrderAsync()
    {
        var runner = new SessionLifecycleRunner();
        var calls = new List<string>();
        runner.AddMethods(
            null,
            [
                (_, _) => { calls.Add("first"); return Task.CompletedTask; },
                (_, _) => { calls.Add("second"); return Task.CompletedTask; }
            ]);
        await OpenSessionAsync(runner);

        var error = await runner.RunTeardownAsync(CancellationToken.None);

        Assert.Null(error);
        Assert.Equal("second,first", string.Join(",", calls));
    }

    [Test]
    public async Task RunTeardownAsync_RunsRemainingHooksAfterOneFailsAsync()
    {
        var runner = new SessionLifecycleRunner();
        var calls = new List<string>();
        runner.AddMethods(
            null,
            [
                (_, _) => { calls.Add("first"); return Task.CompletedTask; },
                (_, _) => throw new InvalidOperationException("teardown boom")
            ]);
        await OpenSessionAsync(runner);

        var error = await runner.RunTeardownAsync(CancellationToken.None);

        Assert.Equal("first", string.Join(",", calls));
        Assert.NotNull(error);
        Assert.Contains("teardown boom", error!);
    }

    [Test]
    public async Task RunTeardownAsync_AggregatesEveryHookFailureAsync()
    {
        var runner = new SessionLifecycleRunner();
        runner.AddMethods(
            null,
            [
                (_, _) => throw new InvalidOperationException("first boom"),
                (_, _) => throw new InvalidOperationException("second boom")
            ]);
        await OpenSessionAsync(runner);

        var error = await runner.RunTeardownAsync(CancellationToken.None);

        Assert.NotNull(error);
        Assert.Contains("first boom", error!);
        Assert.Contains("second boom", error!);
        Assert.Contains("One or more session teardown methods failed.", error!);
    }

    [Test]
    public async Task RunTeardownAsync_ReportsAHookOwnCancellationAsAFailureAsync()
    {
        var runner = new SessionLifecycleRunner();
        runner.AddMethods(null, [(_, _) => throw new OperationCanceledException("hook gave up")]);
        await OpenSessionAsync(runner);

        using var cts = new CancellationTokenSource();
        var error = await runner.RunTeardownAsync(cts.Token);

        Assert.NotNull(error);
        Assert.Contains("does not represent run cancellation", error!);
    }

    [Test]
    public async Task RunTeardownAsync_RunsRemainingHooksThenPropagatesRunCancellationAsync()
    {
        var runner = new SessionLifecycleRunner();
        using var cts = new CancellationTokenSource();
        var laterHookRan = false;
        runner.AddMethods(
            null,
            [
                (_, _) => { laterHookRan = true; return Task.CompletedTask; },
                (_, ct) =>
                {
                    cts.Cancel();
                    ct.ThrowIfCancellationRequested();
                    return Task.CompletedTask;
                }
            ]);
        await OpenSessionAsync(runner);

        await Assert.ThrowsAsync<OperationCanceledException>(() => runner.RunTeardownAsync(cts.Token));
        Assert.True(laterHookRan);
    }

    [Test]
    public async Task RunTeardownAsync_PrefersReportingAFailureOverRunCancellationAsync()
    {
        var runner = new SessionLifecycleRunner();
        using var cts = new CancellationTokenSource();
        runner.AddMethods(
            null,
            [
                (_, _) => throw new InvalidOperationException("teardown boom"),
                (_, ct) =>
                {
                    cts.Cancel();
                    ct.ThrowIfCancellationRequested();
                    return Task.CompletedTask;
                }
            ]);
        await OpenSessionAsync(runner);

        var error = await runner.RunTeardownAsync(cts.Token);

        Assert.NotNull(error);
        Assert.Contains("teardown boom", error!);
        Assert.Contains("The test run was cancelled", error!);
    }

    [Test]
    public async Task RunTeardownAsync_DisposesSharedInstancesAfterEveryHookAsync()
    {
        var calls = new List<string>();
        var runner = new SessionLifecycleRunner(() =>
        {
            calls.Add("dispose");
            return ValueTask.CompletedTask;
        });
        runner.AddMethods(
            null,
            [
                (_, _) => { calls.Add("first"); return Task.CompletedTask; },
                (_, _) => { calls.Add("second"); return Task.CompletedTask; }
            ]);
        await OpenSessionAsync(runner);

        var error = await runner.RunTeardownAsync(CancellationToken.None);

        Assert.Null(error);
        Assert.Equal("second,first,dispose", string.Join(",", calls));
    }

    [Test]
    public async Task RunTeardownAsync_DisposesSharedInstancesEvenAfterAHookFailsAsync()
    {
        var disposed = false;
        var runner = new SessionLifecycleRunner(() =>
        {
            disposed = true;
            return ValueTask.CompletedTask;
        });
        runner.AddMethods(null, [(_, _) => throw new InvalidOperationException("teardown boom")]);
        await OpenSessionAsync(runner);

        var error = await runner.RunTeardownAsync(CancellationToken.None);

        Assert.NotNull(error);
        Assert.True(disposed);
    }

    [Test]
    public async Task RunTeardownAsync_ReportsADisposalFailureAsync()
    {
        var runner = new SessionLifecycleRunner(
            () => throw new InvalidOperationException("dispose boom"));

        var error = await runner.RunTeardownAsync(CancellationToken.None);

        Assert.NotNull(error);
        Assert.Contains("dispose boom", error!);
    }

    [Test]
    public async Task RunTeardownAsync_AggregatesAHookFailureWithADisposalFailureAsync()
    {
        var runner = new SessionLifecycleRunner(
            () => throw new InvalidOperationException("dispose boom"));
        runner.AddMethods(null, [(_, _) => throw new InvalidOperationException("teardown boom")]);
        await OpenSessionAsync(runner);

        var error = await runner.RunTeardownAsync(CancellationToken.None);

        Assert.NotNull(error);
        Assert.Contains("teardown boom", error!);
        Assert.Contains("dispose boom", error!);
        Assert.Contains("One or more session teardown methods failed.", error!);
    }

    [Test]
    public async Task RunTeardownAsync_LetsACriticalDisposalFailureEscapeAsync()
    {
        var runner = new SessionLifecycleRunner(
            () => throw new AggregateException("cleanup failed", new OutOfMemoryException()));

        // The store reports several disposal failures as one aggregate.
        var exception = await Assert.ThrowsAsync<AggregateException>(
            () => runner.RunTeardownAsync(CancellationToken.None));

        Assert.True(exception.InnerExceptions.Any(inner => inner is OutOfMemoryException));
    }

    [Test]
    public async Task RunTeardownAsync_LetsACriticalFailureEscapeThroughACancellationWrapperAsync()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var laterHookRan = false;
        var disposed = false;
        var runner = new SessionLifecycleRunner(() =>
        {
            disposed = true;
            return ValueTask.CompletedTask;
        });
        runner.AddMethods(
            null,
            [
                (_, _) => { laterHookRan = true; return Task.CompletedTask; },
                (_, _) => throw new OperationCanceledException("cancelled", new OutOfMemoryException(), cts.Token)
            ]);
        await OpenSessionAsync(runner);

        var exception = await Assert.ThrowsAsync<OperationCanceledException>(
            () => runner.RunTeardownAsync(cts.Token));

        Assert.True(exception.InnerException is OutOfMemoryException);
        Assert.False(laterHookRan);
        Assert.False(disposed);
    }

    [Test]
    public async Task RunSetupOnceAsync_LetsACriticalFailureEscapeThroughASkipAsync()
    {
        var runner = new SessionLifecycleRunner();
        runner.AddMethods(
            [(_, _) => throw new TestSkippedException("no database available", new OutOfMemoryException())],
            null);

        var exception = await Assert.ThrowsAsync<TestSkippedException>(
            () => runner.RunSetupOnceAsync(CancellationToken.None));

        Assert.True(exception.InnerException is OutOfMemoryException);
        Assert.Null(runner.SkipReason);
    }

    [Test]
    public async Task RunTeardownAsync_ReportsDisposalOwnCancellationAsAFailureAsync()
    {
        var runner = new SessionLifecycleRunner(
            () => throw new OperationCanceledException("disposer gave up"));

        using var cts = new CancellationTokenSource();
        var error = await runner.RunTeardownAsync(cts.Token);

        Assert.NotNull(error);
        Assert.Contains("does not represent run cancellation", error!);
    }

    [Test]
    public async Task Close_ObservesCancellationEvenWhenFinalHookReturnsNormallyAsync()
    {
        using var cts = new CancellationTokenSource();
        var disposed = false;
        var runner = new SessionLifecycleRunner(() =>
        {
            disposed = true;
            return ValueTask.CompletedTask;
        });
        runner.AddMethods(null, [(_, _) =>
        {
            cts.Cancel();
            return Task.CompletedTask;
        }]);
        await runner.RunSetupOnceAsync(cts.Token);
        await Assert.ThrowsAsync<OperationCanceledException>(() => runner.RunTeardownAsync(cts.Token));
        Assert.True(disposed);
    }

    [Test]
    public async Task RunTeardownAsync_SkipsHooksWhenTheRunSelectedNoTestAsync()
    {
        var disposed = false;
        var runner = new SessionLifecycleRunner(() =>
        {
            disposed = true;
            return ValueTask.CompletedTask;
        });
        var teardownCalls = 0;
        runner.AddMethods(null, [(_, _) => { teardownCalls++; return Task.CompletedTask; }]);

        // Not opened: this is the state that a filter without matches leaves behind.
        var error = await runner.RunTeardownAsync(CancellationToken.None);

        Assert.Null(error);
        Assert.Equal(0, teardownCalls);

        Assert.True(disposed);
    }

    [Test]
    public async Task RunTeardownAsync_SkipsHooksWhenSetupWasCancelledBeforeItStartedAsync()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var runner = new SessionLifecycleRunner(() => ValueTask.CompletedTask);
        var setupCalls = 0;
        var teardownCalls = 0;
        runner.AddMethods(
            [(_, _) => { setupCalls++; return Task.CompletedTask; }],
            [(_, _) => { teardownCalls++; return Task.CompletedTask; }]);

        // The gate throws on an already cancelled token, so no hook ever starts.
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => runner.RunSetupOnceAsync(cts.Token));
        var error = await runner.RunTeardownAsync(CancellationToken.None);

        Assert.Equal(0, setupCalls);
        Assert.Null(error);
        Assert.Equal(0, teardownCalls);
    }

    [Test]
    public async Task RunTeardownAsync_RunsHooksForASessionThatDeclaresNoSetupHookAsync()
    {
        var runner = new SessionLifecycleRunner(() => ValueTask.CompletedTask);
        var teardownCalls = 0;
        runner.AddMethods(null, [(_, _) => { teardownCalls++; return Task.CompletedTask; }]);
        await OpenSessionAsync(runner);

        var error = await runner.RunTeardownAsync(CancellationToken.None);

        Assert.Null(error);
        Assert.Equal(1, teardownCalls);
    }

    [Test]
    public async Task RunTeardownAsync_RunsEveryHookAfterSetupThrewPartwayAsync()
    {
        var runner = new SessionLifecycleRunner(() => ValueTask.CompletedTask);
        var setupCalls = new List<string>();
        var teardownCalls = new List<string>();
        runner.AddMethods(
            [
                (_, _) => { setupCalls.Add("first"); return Task.CompletedTask; },
                (_, _) => throw new InvalidOperationException("session setup boom"),
                (_, _) => { setupCalls.Add("third"); return Task.CompletedTask; }
            ],
            [
                (_, _) => { teardownCalls.Add("first"); return Task.CompletedTask; },
                (_, _) => { teardownCalls.Add("second"); return Task.CompletedTask; },
                (_, _) => { teardownCalls.Add("third"); return Task.CompletedTask; }
            ]);

        Assert.NotNull(await runner.RunSetupOnceAsync(CancellationToken.None));
        var error = await runner.RunTeardownAsync(CancellationToken.None);

        Assert.Equal("first", string.Join(",", setupCalls));
        Assert.Null(error);
        Assert.Equal("third,second,first", string.Join(",", teardownCalls));
    }

    // Console.Error is process-global, so this must not overlap anything else reading it.
    [Test]
    [NotInParallel]
    public async Task RunTeardownAsync_SaysOnceThatItSkippedTheHooksAsync()
    {
        var withHooks = new SessionLifecycleRunner(() => ValueTask.CompletedTask);
        withHooks.AddMethods(null, [(_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask]);
        var withoutHooks = new SessionLifecycleRunner(() => ValueTask.CompletedTask);

        var captured = new StringWriter();
        var original = Console.Error;
        Console.SetError(captured);
        try
        {
            await withHooks.RunTeardownAsync(CancellationToken.None);
            await withoutHooks.RunTeardownAsync(CancellationToken.None);
        }
        finally
        {
            Console.SetError(original);
        }

        var lines = captured.ToString()
            .Split('\n')
            .Where(static line => line.Contains("[After(LifecycleScope.Session)]"))
            .ToList();

        Assert.Equal(1, lines.Count);
        Assert.Contains("Skipped 2", lines[0]);
    }

    [Test]
    [NotInParallel(FilterEnvironmentConstraint.Key)]
    public async Task CreateTestSession_RefusesASecondSessionThatMatchesNoTestAsync()
    {
        // Without a test case the session never reaches setup, which shows where the check has to be.
        using var framework = FilterEnvironmentConstraint.CreateFramework(namePattern: "nextunit.no.such.test");

        // If the filter ever stopped emptying the list, the test would silently cover another path.
        var messageBus = new RecordingMessageBus();
        await framework.DiscoverAsync(new SessionUid("session-reuse"), messageBus, CancellationToken.None);
        Assert.Equal(0, messageBus.TestNodeUpdates.Count);

        Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
        Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => framework.CreateTestSessionAsync(CancellationToken.None));
    }

    [Test]
    public async Task ThrowIfSessionClosed_RefusesToOpenASecondSessionAsync()
    {
        var runner = new SessionLifecycleRunner(() => ValueTask.CompletedTask);

        runner.ThrowIfSessionClosed();
        await runner.RunTeardownAsync(CancellationToken.None);

        Assert.Throws<InvalidOperationException>(() => runner.ThrowIfSessionClosed());
    }

    [Test]
    public async Task RunSetupOnceAsync_RefusesToStartASecondSessionAsync()
    {
        var runner = new SessionLifecycleRunner(() => ValueTask.CompletedTask);
        var setupCalls = 0;
        runner.AddMethods([(_, _) => { setupCalls++; return Task.CompletedTask; }], null);

        await runner.RunSetupOnceAsync(CancellationToken.None);
        await runner.RunTeardownAsync(CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => runner.RunSetupOnceAsync(CancellationToken.None));
        Assert.Equal(1, setupCalls);
    }

    [Test]
    public async Task RunSetupOnceAsync_RefusesToStartASecondSessionAfterASkipAsync()
    {
        var runner = new SessionLifecycleRunner(() => ValueTask.CompletedTask);
        runner.AddMethods([(_, _) => throw new TestSkippedException("no database available")], null);

        await runner.RunSetupOnceAsync(CancellationToken.None);
        await runner.RunTeardownAsync(CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => runner.RunSetupOnceAsync(CancellationToken.None));
    }

    [Test]
    public async Task RunTeardownAsync_RefusesToCloseAnAlreadyClosedSessionAsync()
    {
        var disposeCalls = 0;
        var runner = new SessionLifecycleRunner(() =>
        {
            disposeCalls++;
            return ValueTask.CompletedTask;
        });
        var teardownCalls = 0;
        runner.AddMethods(null, [(_, _) => { teardownCalls++; return Task.CompletedTask; }]);
        await OpenSessionAsync(runner);

        await runner.RunTeardownAsync(CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => runner.RunTeardownAsync(CancellationToken.None));
        Assert.Equal(1, teardownCalls);
        Assert.Equal(1, disposeCalls);
    }

    [Test]
    public async Task RunTeardownAsync_RefusesToCloseAgainAfterAFailedTeardownAsync()
    {
        var runner = new SessionLifecycleRunner(() => ValueTask.CompletedTask);
        runner.AddMethods(null, [(_, _) => throw new InvalidOperationException("teardown boom")]);
        await OpenSessionAsync(runner);

        Assert.NotNull(await runner.RunTeardownAsync(CancellationToken.None));

        // The hook throws the same exception type, so only the message tells the two apart.
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => runner.RunTeardownAsync(CancellationToken.None));
        Assert.Contains("already run", exception.Message);
    }

    [Test]
    public async Task TryReportSessionSkipAsync_ReportsNothingWithoutASkipReasonAsync()
    {
        var runner = new SessionLifecycleRunner();
        var sink = new RecordingSink();

        var skipped = await runner.TryReportSessionSkipAsync(
            [TestCaseDescriptorBuilder.For<SampleTestClass>("session.skip.none").Build()],
            sink,
            CancellationToken.None);

        Assert.False(skipped);
        Assert.Equal(0, sink.Skipped.Count);
    }

    [Test]
    public async Task TryReportSessionSkipAsync_ReportsEveryTestAsSkippedWithTheHookReasonAsync()
    {
        var runner = new SessionLifecycleRunner();
        runner.AddMethods([(_, _) => throw new TestSkippedException("no database available")], null);
        await runner.RunSetupOnceAsync(CancellationToken.None);

        var sink = new RecordingSink();
        var testCases = new[]
        {
            TestCaseDescriptorBuilder.For<SampleTestClass>("session.skip.first").Build(),
            TestCaseDescriptorBuilder.For<SecondSampleTestClass>("session.skip.second").Build()
        };

        var skipped = await runner.TryReportSessionSkipAsync(testCases, sink, CancellationToken.None);

        Assert.True(skipped);
        Assert.Equal(2, sink.Skipped.Count);
        Assert.True(sink.Skipped.All(static t => t.SkipReason == "no database available"));
    }

    [Test]
    public async Task TryReportSessionSkipAsync_ObservesCancellationRequestedByTheLastReportAsync()
    {
        var runner = new SessionLifecycleRunner();
        runner.AddMethods([(_, _) => throw new TestSkippedException("no database available")], null);
        await runner.RunSetupOnceAsync(CancellationToken.None);

        using var cts = new CancellationTokenSource();
        var sink = new CancellingSink(cts);

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => runner.TryReportSessionSkipAsync(
                [TestCaseDescriptorBuilder.For<SampleTestClass>("session.skip.cancelled").Build()],
                sink,
                cts.Token));
    }

    private sealed class CancellingSink : ITestExecutionSink
    {
        private readonly CancellationTokenSource _cts;

        public CancellingSink(CancellationTokenSource cts) => _cts = cts;

        public Task ReportPassedAsync(TestCaseDescriptor test, TestResultDetails details = default) => Task.CompletedTask;

        public Task ReportFailedAsync(TestCaseDescriptor test, AssertionFailedException ex, TestResultDetails details = default) => Task.CompletedTask;

        public Task ReportErrorAsync(TestCaseDescriptor test, Exception ex, TestResultDetails details = default) => Task.CompletedTask;

        public Task ReportSkippedAsync(TestCaseDescriptor test, TestResultDetails details = default)
        {
            _cts.Cancel();
            return Task.CompletedTask;
        }
    }
}
