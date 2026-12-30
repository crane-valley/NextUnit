using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

public sealed class TestExecutionEngineTeardownUnwindTests
{
    [Test]
    public async Task BeforeFailure_UnwindsOnlyTheLevelsThatWereEnteredAsync()
    {
        var calls = new HookRecorder();
        var lifecycle = ThreeLevelLifecycle(
            calls,
            failingBefore: "Mid.Before");

        var test = TestCaseDescriptorBuilder
            .For<SampleTestClass>("unwind.before.failure")
            .WithLifecycle(lifecycle)
            .Build();

        var sink = new RecordingSink();
        await new TestExecutionEngine().RunAsync([test], sink, CancellationToken.None);

        Assert.Equal(
            ["Base.Before", "Mid.Before", "Mid.After", "Base.After"],
            calls.Names);
        Assert.Empty(sink.Passed);
        Assert.Single(sink.Errors);
    }

    [Test]
    public async Task TestBodyFailure_UnwindsEveryLevelDerivedToBaseAsync()
    {
        var calls = new HookRecorder();
        var test = TestCaseDescriptorBuilder
            .For<SampleTestClass>("unwind.body.failure")
            .WithLifecycle(ThreeLevelLifecycle(calls))
            .WithMethod(static (_, _) => throw new InvalidOperationException("body boom"))
            .Build();

        var sink = new RecordingSink();
        await new TestExecutionEngine().RunAsync([test], sink, CancellationToken.None);

        Assert.Equal(
            ["Base.Before", "Mid.Before", "Derived.Before", "Derived.After", "Mid.After", "Base.After"],
            calls.Names);

        var error = Assert.Single(sink.Errors);
        Assert.Contains("body boom", error.Exception.Message);
    }

    [Test]
    public async Task PassingTest_StillUnwindsEveryLevelAsync()
    {
        var calls = new HookRecorder();
        var test = TestCaseDescriptorBuilder
            .For<SampleTestClass>("unwind.pass")
            .WithLifecycle(ThreeLevelLifecycle(calls))
            .Build();

        var sink = new RecordingSink();
        await new TestExecutionEngine().RunAsync([test], sink, CancellationToken.None);

        Assert.Equal(
            ["Base.Before", "Mid.Before", "Derived.Before", "Derived.After", "Mid.After", "Base.After"],
            calls.Names);
        Assert.Single(sink.Passed);
    }

    [Test]
    public async Task FailingAfterHook_DoesNotSkipTheRemainingHooksAsync()
    {
        var calls = new HookRecorder();
        var lifecycle = ThreeLevelLifecycle(calls, failingAfter: "Derived.After");

        var test = TestCaseDescriptorBuilder
            .For<SampleTestClass>("unwind.after.failure")
            .WithLifecycle(lifecycle)
            .WithMethod(static (_, _) => throw new InvalidOperationException("body boom"))
            .Build();

        var sink = new RecordingSink();
        await new TestExecutionEngine().RunAsync([test], sink, CancellationToken.None);

        Assert.Equal(
            ["Base.Before", "Mid.Before", "Derived.Before", "Derived.After", "Mid.After", "Base.After"],
            calls.Names);

        var error = Assert.Single(sink.Errors);
        var aggregate = AsAggregate(error.Exception);
        Assert.Contains("body boom", aggregate.InnerExceptions[0].Message);
        Assert.Contains("Derived.After", aggregate.InnerExceptions[1].Message);
    }

    [Test]
    public async Task SeveralTeardownFailures_AreReportedInUnwindOrderAsync()
    {
        var calls = new HookRecorder();
        var lifecycle = ThreeLevelLifecycle(calls, failingAfter: "Derived.After");
        lifecycle = new LifecycleInfo
        {
            BeforeTestMethods = lifecycle.BeforeTestMethods,
            AfterTestMethods =
            [
                calls.Hook("Derived.After", shouldThrow: true),
                calls.Hook("Mid.After", shouldThrow: true),
                calls.Hook("Base.After")
            ],
            TestLevels = lifecycle.TestLevels
        };

        var test = TestCaseDescriptorBuilder
            .For<SampleTestClass>("unwind.after.failures")
            .WithLifecycle(lifecycle)
            .Build();

        var sink = new RecordingSink();
        await new TestExecutionEngine().RunAsync([test], sink, CancellationToken.None);

        var error = Assert.Single(sink.Errors);
        var aggregate = AsAggregate(error.Exception);
        Assert.Equal(2, aggregate.InnerExceptions.Count);
        Assert.Contains("Derived.After", aggregate.InnerExceptions[0].Message);
        Assert.Contains("Mid.After", aggregate.InnerExceptions[1].Message);
    }

    [Test]
    public async Task TeardownFailureOnAPassingTest_FailsItAndIsNotRetriedAsync()
    {
        var bodyInvocations = 0;
        var test = TestCaseDescriptorBuilder
            .For<SampleTestClass>("unwind.teardown.no.retry")
            .WithRetry(3)
            .WithLifecycle(new LifecycleInfo
            {
                AfterTestMethods = [static (_, _) => throw new InvalidOperationException("teardown boom")]
            })
            .WithMethod((_, _) =>
            {
                Interlocked.Increment(ref bodyInvocations);
                return Task.CompletedTask;
            })
            .Build();

        var sink = new RecordingSink();
        await new TestExecutionEngine().RunAsync([test], sink, CancellationToken.None);

        Assert.Equal(1, bodyInvocations);
        Assert.Empty(sink.Passed);
        var error = Assert.Single(sink.Errors);
        Assert.Contains("teardown boom", error.Exception.Message);
    }

    [Test]
    public async Task RuntimeSkipWithTeardownFailure_IsReportedAsAnErrorAsync()
    {
        var test = TestCaseDescriptorBuilder
            .For<SampleTestClass>("unwind.skip.teardown")
            .WithRetry(3)
            .WithLifecycle(new LifecycleInfo
            {
                AfterTestMethods = [static (_, _) => throw new InvalidOperationException("teardown boom")]
            })
            .WithMethod(static (_, _) => throw new TestSkippedException("not today"))
            .Build();

        var sink = new RecordingSink();
        await new TestExecutionEngine().RunAsync([test], sink, CancellationToken.None);

        Assert.Empty(sink.Skipped);
        var error = Assert.Single(sink.Errors);
        var aggregate = AsAggregate(error.Exception);
        Assert.True(aggregate.InnerExceptions[0] is TestSkippedException);
        Assert.Contains("teardown boom", aggregate.InnerExceptions[1].Message);
    }

    [Test]
    public async Task TimedOutTest_UnwindsWithALiveTokenAsync()
    {
        var afterRan = false;
        var hookTokenCancelled = true;
        var contextTokenCancelled = false;

        var test = TestCaseDescriptorBuilder
            .For<SampleTestClass>("unwind.timeout")
            .WithTimeout(50)
            .WithLifecycle(new LifecycleInfo
            {
                AfterTestMethods =
                [
                    (_, token) =>
                    {
                        afterRan = true;
                        hookTokenCancelled = token.IsCancellationRequested;
                        contextTokenCancelled = NextUnit.Core.TestContext.Current!.CancellationToken.IsCancellationRequested;
                        return Task.CompletedTask;
                    }
                ]
            })
            .WithMethod(static async (_, token) => await Task.Delay(TimeSpan.FromSeconds(30), token))
            .Build();

        var sink = new RecordingSink();
        await new TestExecutionEngine().RunAsync([test], sink, CancellationToken.None);

        Assert.True(afterRan);
        Assert.False(hookTokenCancelled);
        Assert.True(contextTokenCancelled);

        var error = Assert.Single(sink.Errors);
        Assert.True(error.Exception is TestTimeoutException);
    }

    [Test]
    public async Task AfterHookObservingRunCancellation_PublishesNoOutcomeAsync()
    {
        using var cts = new CancellationTokenSource();
        var test = TestCaseDescriptorBuilder
            .For<SampleTestClass>("unwind.cancelled")
            .Serial()
            .WithLifecycle(new LifecycleInfo
            {
                AfterTestMethods =
                [
                    (_, token) =>
                    {
                        cts.Cancel();
                        token.ThrowIfCancellationRequested();
                        return Task.CompletedTask;
                    }
                ]
            })
            .Build();

        var sink = new RecordingSink();
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => new TestExecutionEngine().RunAsync([test], sink, cts.Token));

        Assert.Empty(sink.Passed);
        Assert.Empty(sink.Errors);
    }

    [Test]
    public async Task AfterHookThatCancelsAndReturnsNormally_SurfacesCancellationAsync()
    {
        using var cts = new CancellationTokenSource();
        var test = TestCaseDescriptorBuilder
            .For<SampleTestClass>("unwind.cancelled.silently")
            .Serial()
            .WithLifecycle(new LifecycleInfo
            {
                AfterTestMethods =
                [
                    (_, _) =>
                    {
                        cts.Cancel();
                        return Task.CompletedTask;
                    }
                ]
            })
            .Build();

        var sink = new RecordingSink();
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => new TestExecutionEngine().RunAsync([test], sink, cts.Token));

        Assert.Empty(sink.Passed);
    }

    [Test]
    public async Task TeardownFailureCoexistingWithCancellation_IsStillReportedAsync()
    {
        using var cts = new CancellationTokenSource();
        var test = TestCaseDescriptorBuilder
            .For<SampleTestClass>("unwind.cancelled.and.failed")
            .Serial()
            .WithLifecycle(new LifecycleInfo
            {
                AfterTestMethods =
                [
                    (_, token) =>
                    {
                        cts.Cancel();
                        token.ThrowIfCancellationRequested();
                        return Task.CompletedTask;
                    },
                    static (_, _) => throw new InvalidOperationException("teardown boom")
                ]
            })
            .Build();

        var sink = new RecordingSink();
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => new TestExecutionEngine().RunAsync([test], sink, cts.Token));

        var error = Assert.Single(sink.Errors);
        Assert.Contains("teardown boom", error.Exception.Message);
    }

    [Test]
    public async Task TeardownFailureAfterACancelledBody_IsStillReportedAsync()
    {
        using var cts = new CancellationTokenSource();
        var test = TestCaseDescriptorBuilder
            .For<SampleTestClass>("unwind.cancelled.body.and.failed")
            .Serial()
            .WithLifecycle(new LifecycleInfo
            {
                AfterTestMethods = [static (_, _) => throw new InvalidOperationException("teardown boom")]
            })
            .WithMethod((_, token) =>
            {
                cts.Cancel();
                token.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            })
            .Build();

        var sink = new RecordingSink();
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => new TestExecutionEngine().RunAsync([test], sink, cts.Token));

        var error = Assert.Single(sink.Errors);
        Assert.Contains("teardown boom", error.Exception.Message);
    }

    [Test]
    public async Task DescriptorWithoutLevels_UnwindsEveryHookAsync()
    {
        var calls = new HookRecorder();
        var test = TestCaseDescriptorBuilder
            .For<SampleTestClass>("unwind.legacy.shape")
            .WithLifecycle(new LifecycleInfo
            {
                BeforeTestMethods = [calls.Hook("First.Before"), calls.Hook("Second.Before", shouldThrow: true)],
                AfterTestMethods = [calls.Hook("First.After"), calls.Hook("Second.After")]
            })
            .Build();

        var sink = new RecordingSink();
        await new TestExecutionEngine().RunAsync([test], sink, CancellationToken.None);

        Assert.Equal(
            ["First.Before", "Second.Before", "First.After", "Second.After"],
            calls.Names);
    }

    [Test]
    public async Task LevelWithNoBeforeHooks_IsStillEnteredAndUnwoundAsync()
    {
        var calls = new HookRecorder();
        var test = TestCaseDescriptorBuilder
            .For<SampleTestClass>("unwind.after.only.level")
            .WithLifecycle(new LifecycleInfo
            {
                BeforeTestMethods = [calls.Hook("Derived.Before")],
                AfterTestMethods = [calls.Hook("Derived.After"), calls.Hook("Base.After")],
                TestLevels =
                [
                    new LifecycleLevel { BeforeCount = 0, AfterCount = 1 },
                    new LifecycleLevel { BeforeCount = 1, AfterCount = 1 }
                ]
            })
            .Build();

        var sink = new RecordingSink();
        await new TestExecutionEngine().RunAsync([test], sink, CancellationToken.None);

        Assert.Equal(["Derived.Before", "Derived.After", "Base.After"], calls.Names);
    }

    [Test]
    public async Task LevelsThatDoNotPartitionTheHooks_UnwindEverythingAsync()
    {
        var calls = new HookRecorder();
        var test = TestCaseDescriptorBuilder
            .For<SampleTestClass>("unwind.malformed.counts")
            .WithLifecycle(new LifecycleInfo
            {
                BeforeTestMethods = [calls.Hook("Base.Before", shouldThrow: true)],
                AfterTestMethods = [calls.Hook("Derived.After"), calls.Hook("Base.After")],
                TestLevels =
                [
                    new LifecycleLevel { BeforeCount = 1, AfterCount = -3 },
                    new LifecycleLevel { BeforeCount = int.MaxValue, AfterCount = int.MaxValue }
                ]
            })
            .Build();

        var sink = new RecordingSink();
        await new TestExecutionEngine().RunAsync([test], sink, CancellationToken.None);

        Assert.Equal(["Base.Before", "Derived.After", "Base.After"], calls.Names);
        Assert.Single(sink.Errors);
    }


    [Test]
    public async Task ClassSetupFailingPartway_UnwindsOnlyTheEnteredLevelsAsync()
    {
        var calls = new HookRecorder();
        var test = TestCaseDescriptorBuilder
            .For<SampleTestClass>("unwind.class.setup.failure")
            .WithLifecycle(new LifecycleInfo
            {
                BeforeClassMethods =
                [
                    calls.Hook("Base.BeforeClass"),
                    calls.Hook("Mid.BeforeClass", shouldThrow: true),
                    calls.Hook("Derived.BeforeClass")
                ],
                AfterClassMethods =
                [
                    calls.Hook("Derived.AfterClass"),
                    calls.Hook("Mid.AfterClass"),
                    calls.Hook("Base.AfterClass")
                ],
                ClassLevels =
                [
                    new LifecycleLevel { BeforeCount = 1, AfterCount = 1 },
                    new LifecycleLevel { BeforeCount = 1, AfterCount = 1 },
                    new LifecycleLevel { BeforeCount = 1, AfterCount = 1 }
                ]
            })
            .Build();

        var sink = new RecordingSink();
        await new TestExecutionEngine().RunAsync([test], sink, CancellationToken.None);

        Assert.Equal(
            ["Base.BeforeClass", "Mid.BeforeClass", "Mid.AfterClass", "Base.AfterClass"],
            calls.Names);

        var error = Assert.Single(sink.Errors);
        Assert.Equal("unwind.class.setup.failure", error.Test.Id.Value);
        Assert.Contains("Mid.BeforeClass boom", error.Exception.Message);
    }

    [Test]
    public async Task ClassSetupFailure_StillDisposesTheSharedInstanceAsync()
    {
        var calls = new HookRecorder();
        var test = TestCaseDescriptorBuilder
            .For<ThrowingDisposeClass>("unwind.class.setup.dispose")
            .WithLifecycle(new LifecycleInfo
            {
                BeforeClassMethods = [calls.Hook("Base.BeforeClass", shouldThrow: true)],
                AfterClassMethods = [calls.Hook("Base.AfterClass")]
            })
            .Build();

        var sink = new RecordingSink();
        await new TestExecutionEngine().RunAsync([test], sink, CancellationToken.None);

        Assert.Equal(["Base.BeforeClass", "Base.AfterClass"], calls.Names);

        var errorIds = sink.Errors.Select(static e => e.Test.Id.Value).ToList();
        Assert.Contains("unwind.class.setup.dispose", errorIds);
        Assert.Contains(errorIds, static id => id.EndsWith("[ClassDispose]", StringComparison.Ordinal));
    }

    [Test]
    public async Task ClassWithOnlyAfterClassHooks_RunsThemAllAsync()
    {
        var calls = new HookRecorder();
        var test = TestCaseDescriptorBuilder
            .For<SampleTestClass>("unwind.class.after.only")
            .WithLifecycle(new LifecycleInfo
            {
                AfterClassMethods = [calls.Hook("Derived.AfterClass"), calls.Hook("Base.AfterClass")],
                ClassLevels =
                [
                    new LifecycleLevel { BeforeCount = 0, AfterCount = 1 },
                    new LifecycleLevel { BeforeCount = 0, AfterCount = 1 }
                ]
            })
            .Build();

        var sink = new RecordingSink();
        await new TestExecutionEngine().RunAsync([test], sink, CancellationToken.None);

        Assert.Equal(["Derived.AfterClass", "Base.AfterClass"], calls.Names);
        Assert.Single(sink.Passed);
    }

    private static LifecycleInfo ThreeLevelLifecycle(
        HookRecorder calls,
        string? failingBefore = null,
        string? failingAfter = null)
    {
        return new LifecycleInfo
        {
            BeforeTestMethods =
            [
                calls.Hook("Base.Before", failingBefore == "Base.Before"),
                calls.Hook("Mid.Before", failingBefore == "Mid.Before"),
                calls.Hook("Derived.Before", failingBefore == "Derived.Before")
            ],
            AfterTestMethods =
            [
                calls.Hook("Derived.After", failingAfter == "Derived.After"),
                calls.Hook("Mid.After", failingAfter == "Mid.After"),
                calls.Hook("Base.After", failingAfter == "Base.After")
            ],
            TestLevels =
            [
                new LifecycleLevel { BeforeCount = 1, AfterCount = 1 },
                new LifecycleLevel { BeforeCount = 1, AfterCount = 1 },
                new LifecycleLevel { BeforeCount = 1, AfterCount = 1 }
            ]
        };
    }

    private static AggregateException AsAggregate(Exception exception)
    {
        return exception as AggregateException
            ?? throw new AssertionFailedException(
                $"Expected an AggregateException but got {exception.GetType().Name}: {exception.Message}");
    }

    private sealed class HookRecorder
    {
        private readonly object _lock = new();
        private readonly List<string> _names = [];

        public IReadOnlyList<string> Names
        {
            get
            {
                lock (_lock)
                {
                    return _names.ToArray();
                }
            }
        }

        public LifecycleMethodDelegate Hook(string name, bool shouldThrow = false) => (_, _) =>
        {
            lock (_lock)
            {
                _names.Add(name);
            }

            return shouldThrow
                ? throw new InvalidOperationException($"{name} boom")
                : Task.CompletedTask;
        };
    }
}
