using System.Reflection;
using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

public sealed class FailurePropagationTests
{
    private static TestCaseDescriptor Case(
        TestMethodDelegate? body = null, LifecycleInfo? lifecycle = null,
        TestClassFactoryDelegate? factory = null, RetryInfo? retry = null) => new()
        {
            Id = new("Failure.Example"),
            DisplayName = "Example",
            MethodName = "Example",
            TestClass = typeof(FailurePropagationTests),
            TestClassFactory = factory ?? ((_, _) => new object()),
            TestMethod = body ?? ((_, _) => Task.CompletedTask),
            Parallel = new() { NotInParallel = true },
            Lifecycle = lifecycle ?? new(),
            Retry = retry ?? new()
        };

    private static Exception Critical() => new InvalidOperationException("wrapped", new OutOfMemoryException("synthetic"));

    [Test]
    public async Task StaticClassTeardown_ReportsFailureWithoutAnInstanceAsync()
    {
        var sink = new RecordingSink();
        var test = Case(factory: (_, _) => null!, lifecycle: new()
        {
            AfterClassMethods = [(_, _) => throw new InvalidOperationException("after")]
        });
        await new TestExecutionEngine().RunAsync([test], sink, default);
        Assert.Equal("after", Assert.Single(sink.Errors).Exception.Message);
    }

    [Test]
    public async Task SkipCannotHideSiblingFaultAsync()
    {
        var sink = new RecordingSink();
        var test = Case((_, _) => Task.WhenAll(Task.FromException(new TestSkippedException()),
            Task.FromException(new AssertionFailedException("second"))));
        await new TestExecutionEngine().RunAsync([test], sink, default);
        Assert.Empty(sink.Skipped);
        Assert.Contains("second", Assert.Single(sink.Errors).Exception.ToString());
    }

    [Test]
    public async Task MultipleAssertionsAndSkipsKeepTheirClassificationAsync()
    {
        var engine = new TestExecutionEngine();
        var sink = new RecordingSink();
        await engine.RunAsync([Case((_, _) => Task.WhenAll(Task.FromException(new AssertionFailedException("first")),
            Task.FromException(new AssertionFailedException("second"))))], sink, default);
        await engine.RunAsync([Case((_, _) => Task.WhenAll(Task.FromException(new TestSkippedException("first")),
            Task.FromException(new TestSkippedException("second"))))], sink, default);
        Assert.Contains("second", Assert.Single(sink.Failed).Exception.Message);
        Assert.Contains("second", Assert.Single(sink.Skipped).SkipReason!);
        Assert.Empty(sink.Errors);
    }

    [Test]
    public async Task SecondaryCriticalFaultStopsRetriesAsync()
    {
        var calls = 0;
        var test = Case((_, _) =>
        {
            calls++;
            return Task.WhenAll(Task.FromException(new Exception("ordinary")), Task.FromException(Critical()));
        }, retry: new() { Count = 2 });
        await Assert.ThrowsAsync<AggregateException>(() =>
            new TestExecutionEngine().RunAsync([test], new RecordingSink(), default));
        Assert.Equal(1, calls);
    }

    [Test]
    public async Task WrappedCriticalErrorsEscapeCleanupAndRetryAsync()
    {
        foreach (var phase in new[] { "test", "class", "assembly", "policy", "class-dispose" })
        {
            var engine = new TestExecutionEngine();
            var error = Critical();
            var created = 0;
            LifecycleMethodDelegate fail = (_, _) => throw error;
            var cases = phase switch
            {
                "test" => Case(lifecycle: new() { AfterTestMethods = [fail] }),
                "class" => Case(lifecycle: new() { AfterClassMethods = [fail] }),
                "policy" => Case((_, _) => throw new Exception(), retry: new() { Count = 2, PolicyFactory = () => throw error }),
                "class-dispose" => Case(lifecycle: new() { BeforeClassMethods = [(_, _) => Task.CompletedTask] },
                    factory: (_, _) => ++created == 1 ? new Resource(error) : new object()),
                _ => Case()
            };
            if (phase == "assembly")
            {
                engine.SetGlobalAssemblyLifecycle(null, [fail]);
            }
            var escaped = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                engine.RunAsync([cases], new RecordingSink(), default));
            Assert.Same(error, escaped);
        }
    }

    [Test]
    public async Task PriorCancellationCannotMaskCriticalTeardownAsync()
    {
        using var source = new CancellationTokenSource();
        var engine = new TestExecutionEngine();
        var test = Case(lifecycle: new()
        {
            AfterTestMethods = [(_, ct) => { source.Cancel(); throw new OperationCanceledException(ct); }]
        });
        engine.SetGlobalAssemblyLifecycle(null, [(_, ct) => throw new OperationCanceledException("fatal", Critical(), ct)]);
        var failure = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            engine.RunAsync([test], new RecordingSink(), source.Token));
        Assert.True(ExceptionHelper.IsCriticalFailure(failure));
    }

    [Test]
    public async Task BodyCriticalErrorSurvivesCriticalDisposalAsync()
    {
        var first = Critical();
        var test = Case((_, _) => throw first, factory: (_, _) => new Resource(Critical()));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new TestExecutionEngine().RunAsync([test], new RecordingSink(), default));
        Assert.Same(first, error);
    }

    [Test]
    public async Task InterruptedUnwindDoesNotReuseClassStateAsync()
    {
        var setups = 0;
        var engine = new TestExecutionEngine();
        var test = Case(lifecycle: new()
        {
            BeforeClassMethods = [(_, _) => { setups++; return Task.CompletedTask; }],
            AfterClassMethods = [(_, _) => setups == 1 ? throw new OutOfMemoryException("synthetic") : Task.CompletedTask]
        });
        await Assert.ThrowsAsync<OutOfMemoryException>(() => engine.RunAsync([test], new RecordingSink(), default));
        await engine.RunAsync([test], new RecordingSink(), default);
        Assert.Equal(2, setups);
    }

    [Test]
    public async Task ReportingFailureKeepsTheOriginalAsync()
    {
        foreach (var test in new[] { Case((_, _) => throw new Exception("original")),
            Case(lifecycle: new() { BeforeClassMethods = [(_, _) => throw new Exception("original")] }) })
        {
            var sink = new ThrowingReportSink();
            var error = await Assert.ThrowsAsync<AggregateException>(() => new TestExecutionEngine().RunAsync([test], sink, default));
            Assert.Equal("original", error.InnerExceptions[0].Message);
            Assert.Equal("sink is down", error.InnerExceptions[1].Message);
            Assert.Equal(1, sink.ErrorReportAttempts);
        }
    }

    [Test]
    public async Task ReportingCancellationRemainsRunCancellationAsync()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var exception = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            TestExecutionEngine.ReportFinalExceptionAsync(Case(), new ThrowingReportSink(source.Token),
                new Exception("original"), source.Token));
        Assert.Equal(source.Token, exception.CancellationToken);
    }

    [Test]
    public async Task ReflectionRejectsInvalidTasksAndKeepsUserWrapperAsync()
    {
        static Task Invoke(string method) =>
            ReflectionTestInvokerFactory.Create(typeof(Target), method, [])!(null!, [], default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Invoke(nameof(Target.NullTask)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Invoke(nameof(Target.Nested)));
        await Assert.ThrowsAsync<TargetInvocationException>(() => Invoke(nameof(Target.Fault)));
    }

    [Test]
    public async Task SessionErrorsSurviveBrokenFormattingAsync()
    {
        var hooks = new SessionLifecycleRunner();
        hooks.AddMethods([(_, _) => throw new BrokenException()], [(_, _) => throw new BrokenException()]);
        Assert.Contains(nameof(BrokenException), (await hooks.RunSetupOnceAsync(default))!);
        Assert.Contains(nameof(BrokenException), (await hooks.RunTeardownAsync(default))!);
    }

    [Test]
    public void PlatformCanReadExceptionsAfterPublication()
    {
        var broken = new BrokenException();
        var error = Diagnostics.ForReporting(new AggregateException(broken));
        Assert.Contains(nameof(BrokenException), Diagnostics.ForReporting(broken).Message);
        Assert.Contains(nameof(AggregateException), error.ToString());
        Assert.Null(error.InnerException);
    }

    private sealed class Resource(Exception failure) : IDisposable
    {
        public void Dispose() => throw failure;
    }

    private sealed class BrokenException : Exception
    {
        public override string ToString() => throw new FormatException();
        public BrokenException() { }
        public BrokenException(string message) : base(message) { }
        public BrokenException(string message, Exception innerException) : base(message, innerException) { }

        public override string Message => throw new FormatException();
    }

    private static class Target
    {
        public static Task NullTask() => null!;
        public static Task<Task> Nested() => Task.FromResult(Task.CompletedTask);
        public static Task Fault() => Task.FromException(new TargetInvocationException(new TestSkippedException()));
    }
}
