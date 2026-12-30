using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

public sealed class TestExecutionEngineDeferredTests
{
    [Test]
    public async Task ReportedDeferredFailures_BlockDependentsWithoutAbortingTheRunAsync()
    {
        foreach (var source in new[] { CreateThrowingPlaceholder(), CreateEmptyPlaceholder() })
        {
            var prerequisite = new TestCaseId(source.DeferredDataSource!.BaseId);
            TestCaseDescriptor Consumer(string id, bool proceed) => new()
            {
                Id = new TestCaseId(id),
                TestClass = typeof(Target),
                TestClassFactory = static (_, _) => new Target(),
                TestMethod = static (_, _) => Task.CompletedTask,
                Dependencies = [prerequisite],
                DependencyInfos = [new DependencyInfo { DependsOnId = prerequisite, ProceedOnFailure = proceed }]
            };

            var sink = new RecordingSink();
            await new TestExecutionEngine().RunAsync([source, Consumer("strict", false), Consumer("always", true)],
                sink, CancellationToken.None);
            Assert.Equal("always", Assert.Single(sink.Passed).Id.Value);
            Assert.Contains(sink.Skipped, test => test.Id.Value == "strict");
            Assert.Equal(3, sink.Reports.Count);
        }
    }

    [Test]
    public async Task RunAsync_DeferredPlaceholder_ReportsOneResultPerRowAsync()
    {
        var sink = new RecordingSink();
        var placeholder = CreatePlaceholder();

        await new TestExecutionEngine().RunAsync([placeholder], sink, CancellationToken.None);

        Assert.Equal(2, sink.Passed.Count);
        Assert.Empty(sink.Errors);
        Assert.DoesNotContain(sink.Passed, test => test.Id.Value == placeholder.Id.Value);
        Assert.Contains(sink.Passed, test => test.Id.Value == $"{placeholder.Id.Value}[0]");
        Assert.Contains(sink.Passed, test => test.Id.Value == $"{placeholder.Id.Value}[1]");
    }

    [Test]
    public async Task RunAsync_DeferredRows_InheritMethodLevelMetadataAsync()
    {
        var sink = new RecordingSink();

        await new TestExecutionEngine().RunAsync([CreatePlaceholder()], sink, CancellationToken.None);

        Assert.All(sink.Passed, test =>
        {
            Assert.Equal("Deferred", Assert.Single(test.Categories));
            Assert.Null(test.DeferredDataSource);
            Assert.NotNull(test.TestMethodWithArguments);
        });
    }

    [Test]
    public async Task RunAsync_DeferredPlaceholder_ReadsTheSourceExactlyOnceAsync()
    {
        var invocations = 0;
        var placeholder = CreatePlaceholder(() => Interlocked.Increment(ref invocations));

        Assert.Equal(0, invocations);

        await new TestExecutionEngine().RunAsync([placeholder], new RecordingSink(), CancellationToken.None);

        Assert.Equal(1, invocations);
    }

    [Test]
    public async Task RunAsync_DeferredSourceThrows_ReportsErrorOnPlaceholderAndRunsTheRestAsync()
    {
        var sink = new RecordingSink();
        var placeholder = CreateThrowingPlaceholder();
        var ordinary = TestCaseDescriptorBuilder.For<Target>("Tests.Other").Build();

        await new TestExecutionEngine().RunAsync([placeholder, ordinary], sink, CancellationToken.None);

        var failure = Assert.Single(sink.Errors);
        Assert.Equal(placeholder.Id.Value, failure.Test.Id.Value);
        Assert.Equal("data source failed", failure.Exception.Message);
        Assert.Equal("Tests.Other", Assert.Single(sink.Passed).Id.Value);
    }

    [Test]
    public async Task RunAsync_SkippedDeferredPlaceholder_ReportsOneSkipWithoutReadingTheSourceAsync()
    {
        var invocations = 0;
        var sink = new RecordingSink();
        var placeholder = CreatePlaceholder(() => Interlocked.Increment(ref invocations));

        await new TestExecutionEngine().RunAsync(
            [placeholder.WithSkipReason("not today")],
            sink,
            CancellationToken.None);

        Assert.Equal(0, invocations);
        var skipped = Assert.Single(sink.Skipped);
        Assert.Equal(placeholder.Id.Value, skipped.Id.Value);
        Assert.Equal("not today", skipped.SkipReason);
        Assert.Empty(sink.Errors);
    }

    [Test]
    public async Task RunAsync_CancelledBeforeExpansion_PropagatesCancellationAsync()
    {
        var invocations = 0;
        var sink = new RecordingSink();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(
            async () => await new TestExecutionEngine().RunAsync(
                [CreateAsyncPlaceholder(() => Interlocked.Increment(ref invocations))],
                sink,
                cancellation.Token));

        Assert.Equal(0, invocations);
        Assert.Empty(sink.Errors);
    }

    [Test]
    public async Task RunAsync_DeferredSourceWithNoRows_ReportsThePlaceholderAsSkippedAsync()
    {
        var sink = new RecordingSink();
        var placeholder = CreateEmptyPlaceholder();

        await new TestExecutionEngine().RunAsync([placeholder], sink, CancellationToken.None);

        var skipped = Assert.Single(sink.Skipped);
        Assert.Equal(placeholder.Id.Value, skipped.Id.Value);
        Assert.Equal("The deferred data source 'EmptyRows' produced no rows.", skipped.SkipReason);
        Assert.Empty(sink.Errors);
        Assert.Empty(sink.Passed);
    }

    [Test]
    public async Task RunAsync_EmptyDeferredSourceWithFailingSink_PropagatesTheSinkFailureAsync()
    {
        var sink = new SkipRejectingSink();

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await new TestExecutionEngine().RunAsync(
                [CreateEmptyPlaceholder()],
                sink,
                CancellationToken.None));

        Assert.Equal("sink is down", failure.Message);
        Assert.Equal(0, sink.ErrorReportAttempts);
    }

    [Test]
    public async Task RunAsync_AfterDeferredSourceFailure_EngineIsReusableAsync()
    {
        var engine = new TestExecutionEngine();
        var sink = new RecordingSink();

        await engine.RunAsync([CreateThrowingPlaceholder()], sink, CancellationToken.None);
        await engine.RunAsync(
            [TestCaseDescriptorBuilder.For<Target>("Tests.Later").Build()],
            sink,
            CancellationToken.None);

        Assert.Equal("Tests.Later", Assert.Single(sink.Passed).Id.Value);
    }

    private static TestCaseDescriptor CreatePlaceholder(Action? onInvoke = null) =>
        SinglePlaceholder(new TestDataDescriptor
        {
            BaseId = "Tests.Add",
            DisplayName = "Add",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Add),
            DataSourceName = nameof(Rows),
            DataSourceType = typeof(TestExecutionEngineDeferredTests),
            ParameterTypes = [typeof(int), typeof(int), typeof(int)],
            Categories = ["Deferred"],
            DeferredEnumeration = true,
            TestClassFactory = static (_, _) => new Target(),
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask,
            DataSourceProvider = () =>
            {
                onInvoke?.Invoke();
                return Rows();
            }
        });

    private static TestCaseDescriptor CreateThrowingPlaceholder() =>
        SinglePlaceholder(new TestDataDescriptor
        {
            BaseId = "Tests.Broken",
            DisplayName = "Broken",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Add),
            DataSourceName = "BrokenRows",
            DataSourceType = typeof(TestExecutionEngineDeferredTests),
            ParameterTypes = [typeof(int), typeof(int), typeof(int)],
            DeferredEnumeration = true,
            TestClassFactory = static (_, _) => new Target(),
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask,
            DataSourceProvider = static () => throw new InvalidOperationException("data source failed")
        });

    private static TestCaseDescriptor CreateEmptyPlaceholder() =>
        SinglePlaceholder(new TestDataDescriptor
        {
            BaseId = "Tests.Empty",
            DisplayName = "Empty",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Add),
            DataSourceName = "EmptyRows",
            DataSourceType = typeof(TestExecutionEngineDeferredTests),
            ParameterTypes = [typeof(int), typeof(int), typeof(int)],
            DeferredEnumeration = true,
            TestClassFactory = static (_, _) => new Target(),
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask,
            DataSourceProvider = static () => Array.Empty<object[]>()
        });

    private static TestCaseDescriptor CreateAsyncPlaceholder(Action onInvoke) =>
        SinglePlaceholder(new TestDataDescriptor
        {
            BaseId = "Tests.Streamed",
            DisplayName = "Streamed",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Add),
            DataSourceName = "StreamedRows",
            DataSourceType = typeof(TestExecutionEngineDeferredTests),
            ParameterTypes = [typeof(int), typeof(int), typeof(int)],
            DeferredEnumeration = true,
            TestClassFactory = static (_, _) => new Target(),
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask,
            AsyncDataSourceProvider = ct =>
            {
                onInvoke();
                return AsyncDataSourceAdapter.FromTaskAsync(
                    Task.FromResult<IEnumerable<object[]>>(Rows()),
                    ct);
            }
        });

    private static TestCaseDescriptor SinglePlaceholder(TestDataDescriptor descriptor) =>
        TestDataExpander.ExpandSingle(descriptor, CancellationToken.None).Single();

    private static IEnumerable<object[]> Rows()
    {
        yield return [1, 2, 3];
        yield return [4, 5, 9];
    }

    private sealed class Target
    {
        public void Add(int a, int b, int expected)
        {
        }
    }

    private sealed class SkipRejectingSink : ITestExecutionSink
    {
        private int _errorReportAttempts;

        public int ErrorReportAttempts => Volatile.Read(ref _errorReportAttempts);

        public Task ReportPassedAsync(TestCaseDescriptor test, TestResultDetails details = default) =>
            Task.CompletedTask;

        public Task ReportFailedAsync(TestCaseDescriptor test, AssertionFailedException ex, TestResultDetails details = default) =>
            Task.CompletedTask;

        public Task ReportErrorAsync(TestCaseDescriptor test, Exception ex, TestResultDetails details = default)
        {
            Interlocked.Increment(ref _errorReportAttempts);
            return Task.CompletedTask;
        }

        public Task ReportSkippedAsync(TestCaseDescriptor test, TestResultDetails details = default) =>
            throw new InvalidOperationException("sink is down");
    }
}
