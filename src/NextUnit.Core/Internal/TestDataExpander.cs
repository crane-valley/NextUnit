using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace NextUnit.Internal;

/// <summary>
/// Expands <see cref="TestDataDescriptor"/> instances into concrete <see cref="TestCaseDescriptor"/> instances
/// by invoking data source members at runtime.
/// </summary>
/// <remarks>
/// Rows of an asynchronous source are materialized during discovery exactly as synchronous rows
/// are, so both kinds of source produce the same observable set of test cases and stay individually
/// selectable and filterable in an IDE.
/// <para>
/// A descriptor with <see cref="TestDataDescriptor.DeferredEnumeration"/> is the exception: every
/// entry point here yields one placeholder test case for it instead of reading its rows, and
/// <see cref="ExpandDeferredAsync"/> is the only method that enumerates it. That asymmetry is the
/// point -- discovery must stay O(1) per deferred source however it is reached, and only the
/// execution engine is allowed to pay the enumeration cost.
/// </para>
/// <para>
/// <c>[Repeat]</c> multiplies the rows here rather than in the generator, because this descriptor is
/// emitted once per source and the row count appears only once the member runs. A deferred source
/// keeps that property: the placeholder is one test case whatever the count is, and the rows it
/// stands for are multiplied when execution materializes them.
/// </para>
/// </remarks>
internal static class TestDataExpander
{
    /// <summary>
    /// Expands a collection of test data descriptors into test case descriptors.
    /// </summary>
    /// <param name="testDataDescriptors">The test data descriptors to expand.</param>
    /// <returns>A collection of expanded test case descriptors.</returns>
    public static IEnumerable<TestCaseDescriptor> Expand(IEnumerable<TestDataDescriptor> testDataDescriptors) =>
        Expand(testDataDescriptors, CancellationToken.None);

    /// <summary>
    /// Expands a collection of test data descriptors into test case descriptors.
    /// </summary>
    /// <param name="testDataDescriptors">The test data descriptors to expand.</param>
    /// <param name="cancellationToken">The token that cancels row enumeration.</param>
    /// <param name="registryMaxTestCasesPerMethod">
    /// The cap carried by the registry these descriptors came from, or <see langword="null"/> when
    /// the caller has no registry to read it from.
    /// </param>
    /// <returns>A collection of expanded test case descriptors.</returns>
    /// <remarks>
    /// Blocks while draining an asynchronous source. Callers that already have an asynchronous
    /// context should use <see cref="ExpandAsync"/> instead.
    /// </remarks>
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

    /// <summary>
    /// Expands a collection of test data descriptors into test case descriptors, awaiting
    /// asynchronous data source members instead of blocking on them.
    /// </summary>
    /// <param name="testDataDescriptors">The test data descriptors to expand.</param>
    /// <param name="cancellationToken">The token that cancels row enumeration.</param>
    /// <param name="registryMaxTestCasesPerMethod">
    /// The cap carried by the registry these descriptors came from, or <see langword="null"/> when
    /// the caller has no registry to read it from.
    /// </param>
    /// <returns>A task producing the expanded test case descriptors.</returns>
    public static async ValueTask<IReadOnlyList<TestCaseDescriptor>> ExpandAsync(
        IEnumerable<TestDataDescriptor> testDataDescriptors,
        CancellationToken cancellationToken,
        int? registryMaxTestCasesPerMethod = null)
    {
        var testCases = new List<TestCaseDescriptor>();
        await AppendAsync(testCases, testDataDescriptors, cancellationToken, registryMaxTestCasesPerMethod).ConfigureAwait(false);
        return testCases;
    }

    // Only private, unpublished lists may be used here. A failed build discards the list.
    internal static async ValueTask AppendAsync(
        List<TestCaseDescriptor> testCases,
        IEnumerable<TestDataDescriptor> testDataDescriptors,
        CancellationToken cancellationToken,
        int? registryMaxTestCasesPerMethod)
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

            await AppendRowsAsync(testCases, descriptor, cancellationToken, settings).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Enumerates the rows of one deferred descriptor, ignoring
    /// <see cref="TestDataDescriptor.DeferredEnumeration"/>.
    /// </summary>
    /// <param name="descriptor">The descriptor a placeholder was produced for.</param>
    /// <param name="cancellationToken">The run token that cancels enumeration.</param>
    /// <returns>A task producing the test cases the placeholder stands for.</returns>
    /// <remarks>
    /// The single place a deferred source is actually read. Called by
    /// <see cref="TestExecutionEngine"/> before it builds the dependency graph, with the run
    /// cancellation token rather than a discovery one.
    /// <para>
    /// The rows carry the descriptor's <c>[Repeat]</c> count, applied by the same projector the
    /// eager paths use. The repeat factor was checked at discovery. An optional per-source allowance
    /// applies to the rows when this placeholder is expanded.
    /// </para>
    /// </remarks>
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
        CancellationToken cancellationToken, SourceCaseBudget.Settings settings)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var projector = new RowProjector(descriptor, cancellationToken, settings);

        if (descriptor.AsyncDataSourceProvider is { } asyncProvider)
        {
            // Projected row by row instead of materialized and mapped afterwards: holding the whole
            // source as raw rows and again as test cases would put two collections proportional to
            // the source in memory at once, on the one path that exists for sources large enough for
            // that to matter.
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

        // Drain the iterator. Projection and cancellation both belong inside the disposal guard.
        foreach (var _ in ReadRows(data, cancellationToken, Project, budget: projector.Budget))
        {
        }
    }

    internal static IEnumerable<object?> ReadRows(
        IEnumerable source, CancellationToken cancellationToken, object? ownedSource = null) =>
        ReadRows(source, cancellationToken, static row => row, ownedSource);

    // Keep projection inside the guard so a failed Dispose cannot replace a row conversion error.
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
                // A class source can return itself as the enumerator. Rows can still borrow
                // that object, so only the owning store may close it.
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

        // As with an async source, cleanup can cancel discovery after the final move.
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Expands a single test data descriptor into test case descriptors.
    /// </summary>
    /// <param name="descriptor">The test data descriptor to expand.</param>
    /// <returns>A collection of expanded test case descriptors.</returns>
    public static IEnumerable<TestCaseDescriptor> ExpandSingle(TestDataDescriptor descriptor) =>
        ExpandSingle(descriptor, CancellationToken.None);

    /// <summary>
    /// Expands a single test data descriptor into test case descriptors.
    /// </summary>
    /// <param name="descriptor">The test data descriptor to expand.</param>
    /// <param name="cancellationToken">The token that cancels row enumeration.</param>
    /// <param name="registryMaxTestCasesPerMethod">
    /// The cap carried by the registry this descriptor came from, or <see langword="null"/> when the
    /// caller has no registry to read it from, in which case the built-in default applies.
    /// </param>
    /// <returns>A collection of expanded test case descriptors.</returns>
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
        // Checked before the deferred branch as well as before the member is read, so a deferred
        // source is refused for a repeat count the cap would refuse anywhere else. The check needs no
        // rows, which is what lets it run on the one path that must not read any.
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
            // VSTest is synchronous. Start the asynchronous provider off the caller's context.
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

        // VSTest publishes each discovery result immediately. Validate a bounded source
        // before returning its first case, but preserve streaming when no limit is set.
        var buffered = new List<TestCaseDescriptor>();
        AppendSyncRows(buffered, projector, data, cancellationToken);
        foreach (var testCase in buffered)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return testCase;
        }
    }

    /// <summary>
    /// Builds the single test case that represents a deferred source before execution expands it.
    /// </summary>
    /// <remarks>
    /// The identifier is the row prefix without a row index, so it is unique per <c>[TestData]</c>
    /// attribute and still maps back to the descriptor's base id by splitting on the first
    /// <c>':'</c>, which is how the VSTest adapter turns a selected test back into a descriptor.
    /// </remarks>
    private static TestCaseDescriptor CreateDeferredPlaceholder(TestDataDescriptor descriptor) =>
        new TestCaseSeed(descriptor).CreateDeferredPlaceholder(BuildRowIdPrefix(descriptor), descriptor);

    /// <summary>
    /// Builds the identifier prefix shared by every row of one data source.
    /// </summary>
    /// <remarks>
    /// The data source type and member name are part of it so that two <c>[TestData]</c> attributes
    /// naming identically named members on different types cannot collide.
    /// </remarks>
    internal static string BuildRowIdPrefix(TestDataDescriptor descriptor)
    {
        var dataSourceType = descriptor.DataSourceType ?? descriptor.TestClass;
        return $"{descriptor.BaseId}:{dataSourceType.FullName}.{descriptor.DataSourceName}";
    }

    private static IEnumerable<TestCaseDescriptor> ExpandRows(RowProjector projector, IEnumerable data, CancellationToken cancellationToken)
    {
        // One buffer reused across rows rather than a collection per row: [Repeat] makes a single row
        // expand into several test cases, and this path stays lazy, so a caller that stops early
        // still stops the source.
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

    /// <summary>
    /// Turns one raw data row into the test case it expands to.
    /// </summary>
    /// <remarks>
    /// Split out of <see cref="ExpandRows"/> so the deferred asynchronous path can project each row
    /// as it arrives rather than materializing the whole source first. The per-descriptor state --
    /// the seed, the resolved invoker, and the id prefix -- is built once and reused for every row,
    /// which is why this is an object rather than a closure per call.
    /// </remarks>
    private sealed class RowProjector
    {
        private readonly TestCaseSeed _seed;
        private readonly TestMethodWithArgumentsDelegate? _testMethod;
        private readonly string _idPrefix;
        private HashSet<string>? _keys;
        private readonly int? _repeatCount;

        private readonly CancellationToken _cancellationToken;

        public SourceCaseBudget? Budget { get; }

        public RowProjector(TestDataDescriptor descriptor, CancellationToken cancellationToken, SourceCaseBudget.Settings settings)
        {
            _cancellationToken = cancellationToken;
            _idPrefix = BuildRowIdPrefix(descriptor);
            _seed = new TestCaseSeed(descriptor)
            {
                DeferredGroupUid = descriptor.DeferredEnumeration ? _idPrefix : null
            };
            _testMethod = _seed.ResolveTestInvoker();
            _repeatCount = descriptor.RepeatCount;
            Budget = settings.For(_idPrefix, _repeatCount);
        }

        /// <summary>
        /// Appends the test cases one raw data row expands into.
        /// </summary>
        /// <remarks>
        /// Writes into the caller's list instead of returning the cases, because <c>[Repeat]</c>
        /// makes one row expand into several and a per-row collection would allocate an object per
        /// row on the deferred path -- the one path built for sources large enough for that to
        /// matter.
        /// </remarks>
        public void ProjectInto(List<TestCaseDescriptor> testCases, object? dataRow, int index)
        {
            var row = TestDataRowResolver.Resolve(dataRow);
            var rowId = row.CreateId(_idPrefix, index, ref _keys);

            if (_repeatCount is not { } repeatCount)
            {
                testCases.Add(_seed.CreateTestCase(rowId, row.Arguments, index, _testMethod, row));
                return;
            }

            for (var repeatIndex = 0; repeatIndex < repeatCount; repeatIndex++)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                // The suffix is emitted whenever the attribute is present, [Repeat(1)] included,
                // which is what TestCaseEmitter does for every compile-time expansion. Suppressing it
                // for a count of one would make the id depend on the count rather than on the
                // attribute, and raising [Repeat(1)] to [Repeat(2)] would then rename the first
                // iteration's test case. A source with no [Repeat] keeps the bare row id above.
                testCases.Add(_seed.CreateTestCase(
                    $"{rowId}#{repeatIndex}",
                    row.Arguments,
                    index,
                    _testMethod,
                    row,
                    repeatIndex));
            }
        }
    }

    /// <summary>
    /// Drains an asynchronous row sequence into a list, projecting each row as it arrives.
    /// </summary>
    /// <remarks>
    /// Each pending move is raced against the token instead of simply awaited. Handing a token to
    /// a source does not make it observe one, and forwarding a token cancels neither a
    /// <c>MoveNextAsync</c> that is already in flight nor the member call behind it, so a plain
    /// <c>await foreach</c> would let a source that never yields hang discovery with no way out.
    /// This is the outermost consumer of the row sequence, so racing here also covers whatever the
    /// provider delegate wraps.
    /// <para>
    /// When a move is still in progress, cleanup runs only after it completes.
    /// </para>
    /// <para>
    /// Project before the next move so a provider may reuse its row buffer. Append to the
    /// destination rather than returning one result per row because <c>[Repeat]</c> makes a single
    /// row expand into several test cases.
    /// </para>
    /// </remarks>
    private static async ValueTask MaterializeAsync(
        AsyncDataSourceProviderDelegate asyncProvider,
        CancellationToken cancellationToken,
        List<TestCaseDescriptor> rows,
        RowProjector projector)
    {
        // Checked before the provider runs: invoking it starts the member's work, and a
        // task-wrapped member cannot be called back once started, so an already-cancelled request
        // must not reach it at all.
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
                    // The synchronous completion path, which is the common one: taking it avoids
                    // allocating a Task per row.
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
                        // Only an abandoned move leaves the enumerator unusable. One that
                        // completed, successfully or not, can still be disposed normally.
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

            // The per-row check never runs for the move that ends the sequence, so a token cancelled
            // exactly as enumeration finished would otherwise be reported as a complete result.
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

        // The last word on cancellation, after cleanup rather than before it. Cleanup is itself a
        // place a token can be cancelled, and a disposal that completes successfully reports
        // nothing, so without this check the rows would come back as a complete result on a
        // cancelled request. Checking here makes the guarantee uniform: this method never returns
        // rows to a caller whose token was cancelled, wherever the cancellation happened to land.
        cancellationToken.ThrowIfCancellationRequested();
    }

    internal static void HandleDisposalFailure(Exception primary, Exception cleanup, CancellationToken token)
    {
        if (token.IsCancellationRequested && cleanup is OperationCanceledException && !ExceptionHelper.IsCriticalFailure(cleanup))
        {
            // A disposer can cancel discovery but throw with a token of its own.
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

    /// <summary>
    /// Disposes a row enumerator without letting cleanup outlast a cancelled request.
    /// </summary>
    /// <remarks>
    /// A source is free to await non-cancellable cleanup in <c>DisposeAsync</c>, which would hang
    /// discovery just as surely as a move that never completes, so a pending disposal is raced
    /// against the token too. Disposal that completes synchronously, which is the usual case for a
    /// compiler-generated iterator, never reaches the race. Abandoning cleanup can leak whatever
    /// the source held; that is the accepted cost of guaranteeing that cancellation returns.
    /// </remarks>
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
            // Throwing here to make missing data source explicit to the user
            throw new InvalidOperationException(
                $"Test data source '{descriptor.DataSourceName}' not found in type '{dataSourceType.FullName}'");
        }

        return data;
    }

    /// <summary>
    /// Reflection fallback for a member the source generator could not bind.
    /// </summary>
    /// <remarks>
    /// Synchronous only, deliberately. Reading an <c>IAsyncEnumerable&lt;T&gt;</c> or unwrapping a
    /// <c>Task&lt;T&gt;</c> reflectively needs runtime generic instantiation that neither trimming
    /// nor Native AOT can see, which would trade the framework's central guarantee for a path that
    /// is unreachable in practice: the generator binds every static member it can see, and a member
    /// it cannot see fails here for the same reason whether it is synchronous or asynchronous.
    /// The <c>NU0014</c> analyzer rule reports the statically detectable cases at build time.
    /// <para>
    /// Which member the name means is decided by <see cref="DataSourceMemberLookup"/>, which walks
    /// the base chain the way C# does so that this and the compile-time resolver cannot disagree.
    /// </para>
    /// </remarks>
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
            // Unwrap and rethrow the inner exception to preserve original error information
            throw new InvalidOperationException(
                $"Failed to get test data from '{memberName}' in type '{sourceType.FullName}'",
                ex.InnerException ?? ex);
        }
        catch (Exception ex)
        {
            // Handle other reflection-related errors
            throw new InvalidOperationException(
                $"Failed to access test data source '{memberName}' in type '{sourceType.FullName}'",
                ex);
        }
    }

}
