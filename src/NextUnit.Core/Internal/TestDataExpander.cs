using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace NextUnit.Internal;

internal static class TestDataExpander
{
    public static IEnumerable<TestCaseDescriptor> Expand(IEnumerable<TestDataDescriptor> testDataDescriptors) =>
        Expand(testDataDescriptors, CancellationToken.None);

    public static IEnumerable<TestCaseDescriptor> Expand(
        IEnumerable<TestDataDescriptor> testDataDescriptors,
        CancellationToken cancellationToken,
        int? registryMaxTestCasesPerMethod = null)
    {
        var settings = new SourceCaseBudget.Settings();
        foreach (var descriptor in testDataDescriptors)
        {
            foreach (var testCase in ExpandSingle(descriptor, cancellationToken, registryMaxTestCasesPerMethod, settings))
            {
                yield return testCase;
            }
        }
    }

    public static async ValueTask<IReadOnlyList<TestCaseDescriptor>> ExpandAsync(
        IEnumerable<TestDataDescriptor> testDataDescriptors,
        CancellationToken cancellationToken,
        int? registryMaxTestCasesPerMethod = null)
    {
        var testCases = new List<TestCaseDescriptor>();
        await AppendAsync(testCases, testDataDescriptors, cancellationToken, registryMaxTestCasesPerMethod).ConfigureAwait(false);
        return testCases;
    }

    internal static ValueTask AppendAsync(
        List<TestCaseDescriptor> testCases,
        IEnumerable<TestDataDescriptor> testDataDescriptors,
        CancellationToken cancellationToken,
        int? registryMaxTestCasesPerMethod) =>
        AppendAsync(testCases, testDataDescriptors, cancellationToken, registryMaxTestCasesPerMethod, replay: null);

    internal static async ValueTask AppendAsync(
        List<TestCaseDescriptor> testCases,
        IEnumerable<TestDataDescriptor> testDataDescriptors,
        CancellationToken cancellationToken,
        int? registryMaxTestCasesPerMethod,
        ReplayRowSelection? replay)
    {
        var settings = new SourceCaseBudget.Settings();
        foreach (var descriptor in testDataDescriptors)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TestCaseExpansionLimits.EnsureRepeatWithinLimit(
                descriptor.MethodName,
                descriptor.RepeatCount,
                registryMaxTestCasesPerMethod);

            if (descriptor.DeferredEnumeration)
            {
                testCases.Add(CreateDeferredPlaceholder(descriptor));
                continue;
            }

            await AppendRowsAsync(testCases, descriptor, cancellationToken, settings, replay).ConfigureAwait(false);
        }
    }

    public static async ValueTask<IReadOnlyList<TestCaseDescriptor>> ExpandDeferredAsync(
        TestDataDescriptor descriptor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        cancellationToken.ThrowIfCancellationRequested();
        TestCaseExpansionLimits.EnsureRepeatIsPositive(descriptor.MethodName, descriptor.RepeatCount);
        var rows = new List<TestCaseDescriptor>();
        await AppendRowsAsync(rows, descriptor, cancellationToken, new SourceCaseBudget.Settings()).ConfigureAwait(false);
        return rows;
    }

    private static async ValueTask AppendRowsAsync(
        List<TestCaseDescriptor> rows, TestDataDescriptor descriptor,
        CancellationToken cancellationToken, SourceCaseBudget.Settings settings, ReplayRowSelection? replay = null)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var projector = new RowProjector(descriptor, cancellationToken, settings, replay);

        if (descriptor.AsyncDataSourceProvider is { } asyncProvider)
        {
            await MaterializeAsync(asyncProvider, cancellationToken, rows, projector)
                .ConfigureAwait(false);
            return;
        }

        AppendSyncRows(rows, projector, ResolveSyncRows(descriptor), cancellationToken);
    }

    private static void AppendSyncRows(
        List<TestCaseDescriptor> rows, RowProjector projector, IEnumerable data, CancellationToken cancellationToken)
    {
        var index = 0;
        int Project(object? row)
        {
            projector.ProjectInto(rows, row, index);
            return index++;
        }

        foreach (var _ in ReadRows(data, cancellationToken, Project, budget: projector.Budget))
        {
        }
    }

    internal static IEnumerable<object?> ReadRows(
        IEnumerable source, CancellationToken cancellationToken, object? ownedSource = null) =>
        ReadRows(source, cancellationToken, static row => row, ownedSource);

    // Projection stays inside the guard, so a failed Dispose cannot replace a row conversion error.
    internal static IEnumerable<T> ReadRows<T>(
        IEnumerable source, CancellationToken cancellationToken, Func<object?, T> project, object? ownedSource = null,
        SourceCaseBudget? budget = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var iterator = source.GetEnumerator();
        Exception? failure = null;
        try
        {
            while (true)
            {
                T row;
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var hasRow = iterator.MoveNext();
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!hasRow)
                    {
                        break;
                    }
                    budget?.AcceptRow();
                    row = project(iterator.Current);
                    cancellationToken.ThrowIfCancellationRequested();
                }
                catch (Exception ex)
                {
                    failure = ex;
                    throw;
                }
                yield return row;
            }
        }
        finally
        {
            try
            {
                // A class source can be its own enumerator, and rows can still borrow it, so only the store may close it.
                var inner = iterator is DataSourceAdapter.ITypedEnumerator typed ? typed.Inner : iterator;
                if (!ReferenceEquals(inner, ownedSource))
                {
                    (iterator as IDisposable)?.Dispose();
                }
            }
            catch (Exception ex) when (failure is not null)
            {
                HandleDisposalFailure(failure, ex, cancellationToken);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    public static IEnumerable<TestCaseDescriptor> ExpandSingle(TestDataDescriptor descriptor) =>
        ExpandSingle(descriptor, CancellationToken.None);

    public static IEnumerable<TestCaseDescriptor> ExpandSingle(
        TestDataDescriptor descriptor,
        CancellationToken cancellationToken,
        int? registryMaxTestCasesPerMethod = null) =>
        ExpandSingle(descriptor, cancellationToken, registryMaxTestCasesPerMethod, settings: null);

    private static IEnumerable<TestCaseDescriptor> ExpandSingle(
        TestDataDescriptor descriptor, CancellationToken cancellationToken,
        int? registryMaxTestCasesPerMethod, SourceCaseBudget.Settings? settings)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TestCaseExpansionLimits.EnsureRepeatWithinLimit(
            descriptor.MethodName,
            descriptor.RepeatCount,
            registryMaxTestCasesPerMethod);

        if (descriptor.DeferredEnumeration)
        {
            yield return CreateDeferredPlaceholder(descriptor);
            yield break;
        }

        settings ??= new SourceCaseBudget.Settings();
        if (descriptor.AsyncDataSourceProvider is not null)
        {
            var rows = new List<TestCaseDescriptor>();
            Task.Run(() => AppendRowsAsync(rows, descriptor, cancellationToken, settings).AsTask(), cancellationToken)
                .GetAwaiter().GetResult();
            foreach (var row in rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return row;
            }
            yield break;
        }

        var projector = new RowProjector(descriptor, cancellationToken, settings);
        var data = ResolveSyncRows(descriptor);
        if (projector.Budget is null)
        {
            foreach (var testCase in ExpandRows(projector, data, cancellationToken))
            {
                yield return testCase;
            }
            yield break;
        }

        // VSTest publishes each case at once, so a bounded source is checked in full before its first case.
        var buffered = new List<TestCaseDescriptor>();
        AppendSyncRows(buffered, projector, data, cancellationToken);
        foreach (var testCase in buffered)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return testCase;
        }
    }

    private static TestCaseDescriptor CreateDeferredPlaceholder(TestDataDescriptor descriptor) =>
        new TestCaseSeed(descriptor).CreateDeferredPlaceholder(BuildRowIdPrefix(descriptor), descriptor);

    // The VSTest adapter finds the descriptor of a row by splitting its ID on the first ':'.
    internal static string BuildRowIdPrefix(TestDataDescriptor descriptor)
    {
        var dataSourceType = descriptor.DataSourceType ?? descriptor.TestClass;
        return $"{descriptor.BaseId}:{dataSourceType.FullName}.{descriptor.DataSourceName}";
    }

    private static IEnumerable<TestCaseDescriptor> ExpandRows(RowProjector projector, IEnumerable data, CancellationToken cancellationToken)
    {
        var rowTestCases = new List<TestCaseDescriptor>();

        var index = 0;
        List<TestCaseDescriptor> Project(object? row)
        {
            rowTestCases.Clear();
            projector.ProjectInto(rowTestCases, row, index);
            return rowTestCases;
        }
        foreach (var cases in ReadRows(data, cancellationToken, Project))
        {
            foreach (var testCase in cases)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return testCase;
            }

            index++;
        }
    }

    private sealed class RowProjector
    {
        private readonly TestCaseSeed _seed;
        private readonly TestMethodWithArgumentsDelegate? _testMethod;
        private readonly string _idPrefix;
        private HashSet<string>? _keys;
        private readonly int? _repeatCount;
        private readonly ReplayRowSelection? _replay;

        private readonly CancellationToken _cancellationToken;

        public SourceCaseBudget? Budget { get; }

        public RowProjector(TestDataDescriptor descriptor, CancellationToken cancellationToken,
            SourceCaseBudget.Settings settings, ReplayRowSelection? replay = null)
        {
            _cancellationToken = cancellationToken;
            _replay = replay;
            _idPrefix = BuildRowIdPrefix(descriptor);
            _seed = new TestCaseSeed(descriptor)
            {
                DeferredGroupUid = descriptor.DeferredEnumeration ? _idPrefix : null
            };
            _testMethod = _seed.ResolveTestInvoker();
            _repeatCount = descriptor.RepeatCount;
            Budget = settings.For(_idPrefix, _repeatCount);
        }

        public void ProjectInto(List<TestCaseDescriptor> testCases, object? dataRow, int index)
        {
            var row = TestDataRowResolver.Resolve(dataRow);
            var ids = row.GetCaseIds(_idPrefix, index, ref _keys, _repeatCount, _seed, _replay);
            while (ids.TryTake(_cancellationToken, out var id, out var repeatIndex))
            {
                testCases.Add(_seed.CreateTestCase(id, row.Arguments, index, _testMethod, row, repeatIndex));
            }
        }
    }

    // A source may ignore its token, and no token stops a MoveNextAsync in flight, so each move is raced against it.
    private static async ValueTask MaterializeAsync(
        AsyncDataSourceProviderDelegate asyncProvider,
        CancellationToken cancellationToken,
        List<TestCaseDescriptor> rows,
        RowProjector projector)
    {
        // Invoking the provider starts work that cannot be called back.
        cancellationToken.ThrowIfCancellationRequested();

        var index = 0;
        var enumerator = asyncProvider(cancellationToken).GetAsyncEnumerator(cancellationToken);
        var enumeratorIsDisposable = true;
        Exception? failure = null;

        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var move = enumerator.MoveNextAsync();

                bool hasRow;
                if (move.IsCompleted)
                {
                    hasRow = move.GetAwaiter().GetResult();
                }
                else
                {
                    var moveTask = move.AsTask();
                    try
                    {
                        hasRow = await moveTask.WaitAsync(cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        // Only an abandoned move leaves the enumerator unusable.
                        enumeratorIsDisposable = moveTask.IsCompleted;

                        if (!enumeratorIsDisposable)
                        {
                            var cleanup = Task.Run(async () =>
                            {
                                await ((Task)moveTask).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                                await enumerator.DisposeAsync().ConfigureAwait(false);
                            });
                            DiscoveryCancellation.Track(cleanup, cancellationToken);
                            AbandonedWork.Observe(cleanup);
                        }
                        else if (!moveTask.IsCompletedSuccessfully)
                        {
                            AbandonedWork.Observe(moveTask);
                        }
                    }
                }

                if (!hasRow)
                {
                    break;
                }

                cancellationToken.ThrowIfCancellationRequested();
                projector.Budget?.AcceptRow();
                projector.ProjectInto(rows, enumerator.Current, index);
                index++;
            }

            // The per-row check never runs for the move that ends the sequence.
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (Exception ex)
        {
            failure = ex;
            throw;
        }
        finally
        {
            if (enumeratorIsDisposable)
            {
                try
                {
                    await DisposeEnumeratorAsync(enumerator, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (failure is not null)
                {
                    HandleDisposalFailure(failure, ex, cancellationToken);
                }
            }
        }

        // Cleanup can cancel the token too, and a successful disposal reports nothing.
        cancellationToken.ThrowIfCancellationRequested();
    }

    internal static void HandleDisposalFailure(Exception primary, Exception cleanup, CancellationToken token)
    {
        if (token.IsCancellationRequested && cleanup is OperationCanceledException && !ExceptionHelper.IsCriticalFailure(cleanup))
        {
            return;
        }
        if (!ExceptionHelper.IsCriticalFailure(cleanup) &&
            (ExceptionHelper.IsCriticalFailure(primary) ||
             primary is OperationCanceledException cancelled && RunCancellationClassifier.IsRunCancellation(cancelled, token)))
        {
            Diagnostics.SafeWriteError("Disposing an interrupted data source failed", cleanup);
            return;
        }
        throw new AggregateException(primary, cleanup);
    }

    // Cleanup may ignore cancellation, so it is raced as well. An abandoned one can leak what the source held.
    private static async ValueTask DisposeEnumeratorAsync(IAsyncDisposable enumerator, CancellationToken cancellationToken)
    {
        var dispose = enumerator.DisposeAsync();
        if (dispose.IsCompleted)
        {
            dispose.GetAwaiter().GetResult();
            return;
        }

        var disposeTask = dispose.AsTask();
        try
        {
            await disposeTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (!disposeTask.IsCompletedSuccessfully)
            {
                DiscoveryCancellation.Track(disposeTask, cancellationToken);
                AbandonedWork.Observe(disposeTask);
            }
        }
    }

    private static IEnumerable ResolveSyncRows(TestDataDescriptor descriptor)
    {
        var dataSourceType = descriptor.DataSourceType ?? descriptor.TestClass;
        var data = descriptor.DataSourceProvider is { } provider
            ? provider() as IEnumerable ?? throw new InvalidOperationException(
                $"Test data source '{descriptor.DataSourceName}' on '{dataSourceType.FullName}' returned null or a non-enumerable value.")
            : GetTestData(dataSourceType, descriptor.DataSourceName);

        if (data is null)
        {
            throw new InvalidOperationException(
                $"Test data source '{descriptor.DataSourceName}' not found in type '{dataSourceType.FullName}'");
        }

        return data;
    }

    // Synchronous only: reading IAsyncEnumerable<T> or Task<T> by reflection needs generic instantiation
    // that trimming and Native AOT cannot see.
    private static IEnumerable? GetTestData(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)] Type sourceType,
        string memberName)
    {
        try
        {
            return DataSourceMemberLookup.TryReadStaticMember(sourceType, memberName, out var value)
                ? value as IEnumerable
                : null;
        }
        catch (TargetInvocationException ex)
        {
            throw new InvalidOperationException(
                $"Failed to get test data from '{memberName}' in type '{sourceType.FullName}'",
                ex.InnerException ?? ex);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Failed to access test data source '{memberName}' in type '{sourceType.FullName}'",
                ex);
        }
    }

}
