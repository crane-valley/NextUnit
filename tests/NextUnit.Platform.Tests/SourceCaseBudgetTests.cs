using System.Collections;
using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

[NotInParallel]
public sealed class SourceCaseBudgetTests
{
    private const string Variable = "NEXTUNIT_MAX_SOURCE_CASES";

    [Test]
    public async Task EachSourceGetsWholeRowsIncludingRepeatsAsync()
    {
        using var limit = EnvironmentVariableGuard.Set(Variable, "4");
        var first = Member(() => new Rows(2), repeats: 2);
        var second = Member(null, _ => new Rows(2), repeats: 2, name: "Other");
        var cases = await TestDataExpander.ExpandAsync([first, second], default);
        Assert.Equal(8, cases.Count);
        Assert.Equal(8, cases.Select(test => test.Id.Value).Distinct().Count());
        Assert.Equal(cases.Select(test => test.Id.Value).ToArray(),
            TestDataExpander.Expand([first, second]).Select(test => test.Id.Value).ToArray());
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task OverflowStopsBeforeReadingOrPublishingTheExtraRowAsync(bool asyncSource, bool syncConsumer)
    {
        using var limit = EnvironmentVariableGuard.Set(Variable, "5");
        var rows = new Rows(7);
        var source = asyncSource ? Member(null, _ => rows, repeats: 2) : Member(() => rows, repeats: 2);
        InvalidOperationException error;
        if (syncConsumer)
        {
            using var iterator = TestDataExpander.ExpandSingle(source).GetEnumerator();
            error = Assert.Throws<InvalidOperationException>(() => iterator.MoveNext());
        }
        else
        {
            error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => TestDataExpander.ExpandAsync([source], default).AsTask());
        }
        Assert.Contains(Variable + "=5", error.Message);
        Assert.Contains($"Tests.Read:{typeof(SourceCaseBudgetTests).FullName}.Source", error.Message);
        Assert.Equal(3, rows.Moves);
        Assert.Equal(2, rows.Reads);
        Assert.Equal(1, rows.Disposals);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Replay_CountsUnselectedRowsAndRepeatsBeforeCleanupAsync(bool asyncSource)
    {
        using var limit = EnvironmentVariableGuard.Set(Variable, "5");
        var rows = new Rows(7);
        var source = asyncSource ? Member(null, _ => rows, repeats: 2) : Member(() => rows, repeats: 2);
        var uid = TestDataExpander.BuildRowIdPrefix(source) + "[0]#1";
        var replay = new ReplayRowSelection([uid], skipUserFormatting: false);
        var cases = new List<TestCaseDescriptor>();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TestDataExpander.AppendAsync(cases, [source], default, null, replay).AsTask());
        Assert.Contains(Variable + "=5", error.Message);
        Assert.Equal(uid, Assert.Single(cases).Id.Value);
        Assert.Equal(3, rows.Moves);
        Assert.Equal(2, rows.Reads);
        Assert.Equal(1, rows.Disposals);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Replay_DoesNotStopBeforeCancellationOrFailedCleanupAsync(bool cancel)
    {
        using var cancellation = new CancellationTokenSource();
        var rows = new Rows(2, onSecondMove: cancel ? cancellation.Cancel : null,
            onDispose: cancel ? null : () => throw new InvalidOperationException("failed cleanup"));
        var source = Member(null, _ => rows, repeats: 1);
        var uid = TestDataExpander.BuildRowIdPrefix(source) + "[0]#0";
        var replay = new ReplayRowSelection([uid], skipUserFormatting: false);
        var cases = new List<TestCaseDescriptor>();
        Task Expand() => TestDataExpander.AppendAsync(cases, [source], cancellation.Token, null, replay).AsTask();
        if (cancel)
        {
            var error = await Assert.ThrowsAsync<OperationCanceledException>(Expand);
            Assert.Equal(cancellation.Token, error.CancellationToken);
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(Expand);
            Assert.Equal("failed cleanup", error.Message);
        }
        Assert.Equal(uid, Assert.Single(cases).Id.Value);
        Assert.Equal(1, rows.Disposals);
    }

    [Test]
    public async Task Replay_StillEvaluatesCustomLabelsOnUnselectedRowsAsync()
    {
        var source = Member(() => new ITestDataRow[] { new TestDataRow<int>(1) { Key = "one" }, new InvalidLabels() });
        var uid = TestDataExpander.BuildRowIdPrefix(source) + "[key-one]";
        var replay = new ReplayRowSelection([uid], skipUserFormatting: true);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TestDataExpander.AppendAsync([], [source], default, null, replay).AsTask());
        Assert.Equal("label lookup failed", error.Message);
    }

    private sealed class InvalidLabels : ITestDataRow, IReadOnlyList<string>
    {
        public object Data => 2;
        public string? DisplayName => null;
        public IReadOnlyList<string> Categories => this;
        public IReadOnlyList<string> Tags => Array.Empty<string>();
        public string? SkipReason => null;
        public int Count => throw new InvalidOperationException("label lookup failed");
        public string this[int index] => throw new NotSupportedException();
        public IEnumerator<string> GetEnumerator() => throw new NotSupportedException();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Test]
    public async Task InvalidOptionsFailBeforeCallingTheProviderAsync()
    {
        var calls = 0;
        var source = Member(() => { calls++; return new Rows(0); });
        foreach (var value in new[] { "0", "-1", "+4", " 2", "2147483648", "not-a-limit" })
        {
            using var invalid = EnvironmentVariableGuard.Set(Variable, value);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => TestDataExpander.ExpandAsync([source], default).AsTask());
            Assert.Contains(Variable, error.Message);
            Assert.False(error.Message.Contains("not-a-limit", StringComparison.Ordinal));
        }
        Assert.Equal(0, calls);
    }

    [Test]
    public void UnboundedDiscoveryStreamsAndReEnumerationReadsNewSettings()
    {
        using var unset = EnvironmentVariableGuard.Set(Variable, null);
        var rows = new List<Rows>();
        var cases = TestDataExpander.ExpandSingle(Member(() =>
        {
            rows.Add(new Rows(10));
            return rows[^1];
        }));
        _ = cases.First();
        Assert.Equal(1, rows[0].Moves);
        Assert.Equal(1, rows[0].Disposals);

        using var limit = EnvironmentVariableGuard.Set(Variable, "1");
        Assert.Throws<InvalidOperationException>(() => cases.First());
        Assert.Equal(2, rows[1].Moves);
        Assert.Equal(1, rows[1].Disposals);
    }

    [Test]
    public async Task DeferredLimitIsAppliedOnlyAtExecutionAndFailsTheGroupAsync()
    {
        using var limit = EnvironmentVariableGuard.Set(Variable, "1");
        var rows = new Rows(2);
        var source = Member(null, _ => rows, deferred: true);
        var placeholder = Assert.Single(await TestDataExpander.ExpandAsync([source], default));
        Assert.Equal(0, rows.Moves);
        var sink = new RecordingSink();
        await new TestExecutionEngine().RunAsync([placeholder], sink, default);
        var error = Assert.Single(sink.Errors);
        Assert.Equal(placeholder.Id.Value, error.Test.Id.Value);
        Assert.Contains(Variable, error.Exception.Message);
        Assert.Empty(sink.Passed);
        Assert.Equal(1, rows.Disposals);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void ClassReplay_ValidatesTheNextMoveAndLeavesDisposalToTheStore(bool cancel)
    {
        using var limit = EnvironmentVariableGuard.Set(Variable, "2");
        using var cancellation = new CancellationTokenSource();
        var rows = new Rows(2, onSecondMove: cancel ? cancellation.Cancel : null);
        var descriptor = new ClassDataSourceDescriptor
        {
            BaseId = "Tests.Read",
            TestClass = typeof(SourceCaseBudgetTests),
            MethodName = "Read",
            ParameterTypes = [typeof(int)],
            RepeatCount = 2,
            DataSourceTypes = [typeof(Rows)],
            DataSourceFactories = [() => rows],
            SharedType = SharedType.None
        };
        var uid = ClassDataSourceExpander.BuildRowIdPrefix(descriptor) + "[0]#0";
        var selection = new ReplayRowSelection([uid], skipUserFormatting: false);
        var store = new SharedInstanceStore(cancellation.Token);
        try
        {
            void ReadFirst() => ClassDataSourceExpander.Expand([descriptor], null, store, selection).First();
            if (cancel)
            {
                Assert.Equal(cancellation.Token, Assert.Throws<OperationCanceledException>(ReadFirst).CancellationToken);
            }
            else
            {
                var error = Assert.Throws<InvalidOperationException>(ReadFirst);
                Assert.Contains(Variable + "=2", error.InnerException!.Message);
            }
            Assert.Equal(2, rows.Moves);
            Assert.Equal(1, rows.Reads);
            Assert.Equal(0, rows.Disposals);
        }
        finally
        {
            store.DisposeAll();
        }
        Assert.Equal(1, rows.Disposals);
    }

    [Test]
    public void ClassSourcesShareOneLimitAcrossTheTypesOfADescriptor()
    {
        using var limit = EnvironmentVariableGuard.Set(Variable, "4");
        var sources = new[] { new Rows(2), new Rows(1) };
        var descriptor = new ClassDataSourceDescriptor
        {
            BaseId = "Tests.Read",
            TestClass = typeof(SourceCaseBudgetTests),
            MethodName = "Read",
            ParameterTypes = [typeof(int)],
            RepeatCount = 2,
            DataSourceTypes = [typeof(Rows), typeof(Rows)],
            DataSourceFactories = [() => sources[0], () => sources[1]],
            SharedType = SharedType.None
        };
        var store = new SharedInstanceStore();
        try
        {
            var error = Assert.Throws<InvalidOperationException>(
                () => ClassDataSourceExpander.ExpandSingle(descriptor, store: store).First());
            Assert.Contains(typeof(Rows).FullName!, error.Message);
            Assert.Contains(Variable, error.InnerException!.Message);
            Assert.Contains("Tests.Read", error.InnerException.Message);
            Assert.Equal(2, sources[0].Reads);
            Assert.Equal(0, sources[1].Reads);
            Assert.Equal(1, sources[1].Moves);
            Assert.All(sources, source => Assert.Equal(0, source.Disposals));
        }
        finally
        {
            store.DisposeAll();
        }
        Assert.All(sources, source => Assert.Equal(1, source.Disposals));
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CancellationDuringTheExtraMoveWinsOverTheLimitAsync(bool asyncSource)
    {
        using var limit = EnvironmentVariableGuard.Set(Variable, "1");
        using var cancellation = new CancellationTokenSource();
        var rows = new Rows(2, onSecondMove: cancellation.Cancel);
        var source = asyncSource ? Member(null, _ => rows) : Member(() => rows);
        var error = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            TestDataExpander.ExpandAsync([source], cancellation.Token).AsTask());
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(1, rows.Disposals);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CancellationWhileReadingARowSurvivesCleanupFailureAsync(bool syncConsumer)
    {
        using var limit = EnvironmentVariableGuard.Set(Variable, "2");
        using var cancellation = new CancellationTokenSource();
        var rows = new Rows(2, onRead: cancellation.Cancel, onDispose: () => throw new InvalidOperationException("cleanup"));
        var source = Member(() => rows);
        var error = syncConsumer
            ? Assert.Throws<OperationCanceledException>(() => TestDataExpander.ExpandSingle(source, cancellation.Token).First())
            : await Assert.ThrowsAsync<OperationCanceledException>(() =>
                TestDataExpander.ExpandAsync([source], cancellation.Token).AsTask());
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(1, rows.Disposals);
    }

    [Test]
    public void CancellationDuringSynchronousCleanupPreventsPublication()
    {
        using var limit = EnvironmentVariableGuard.Set(Variable, "1");
        using var cancellation = new CancellationTokenSource();
        var rows = new Rows(1, onDispose: cancellation.Cancel);
        Assert.Throws<OperationCanceledException>(() =>
            TestDataExpander.ExpandSingle(Member(() => rows), cancellation.Token).First());
        Assert.Equal(1, rows.Disposals);
    }

    private static TestDataDescriptor Member(DataSourceProviderDelegate? sync,
        AsyncDataSourceProviderDelegate? asyncProvider = null, int? repeats = null, bool deferred = false, string name = "Source") =>
        new()
        {
            BaseId = "Tests.Read",
            TestClass = typeof(SourceCaseBudgetTests),
            MethodName = "Read",
            DataSourceName = name,
            ParameterTypes = [typeof(int)],
            DataSourceProvider = sync,
            AsyncDataSourceProvider = asyncProvider,
            RepeatCount = repeats,
            DeferredEnumeration = deferred,
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask
        };

    private sealed class Rows(int count, Action? onSecondMove = null, Action? onRead = null, Action? onDispose = null)
        : IEnumerable, IEnumerator, IDisposable, IAsyncEnumerable<object?>, IAsyncEnumerator<object?>
    {
        public int Moves { get; private set; }
        public int Reads { get; private set; }
        public int Disposals { get; private set; }

        public object Current
        {
            get
            {
                onRead?.Invoke();
                return new object[] { ++Reads };
            }
        }

        public IEnumerator GetEnumerator() => this;
        public IAsyncEnumerator<object?> GetAsyncEnumerator(CancellationToken cancellationToken) => this;
        public bool MoveNext()
        {
            if (++Moves == 2)
            {
                onSecondMove?.Invoke();
            }
            return Moves <= count;
        }
        public ValueTask<bool> MoveNextAsync() => ValueTask.FromResult(MoveNext());
        public void Reset() => throw new NotSupportedException();
        public void Dispose()
        {
            Disposals++;
            onDispose?.Invoke();
        }
        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
