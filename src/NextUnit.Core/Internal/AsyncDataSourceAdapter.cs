using System.Collections;
using System.Runtime.CompilerServices;

namespace NextUnit.Internal;

// C# has no async iterator lambda, so the generator cannot inline these conversions.
public static class AsyncDataSourceAdapter
{
    public static async IAsyncEnumerable<object?> FromAsyncEnumerableAsync<TRow>(
        IAsyncEnumerable<TRow> source,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);

        cancellationToken.ThrowIfCancellationRequested();
        var iterator = source.GetAsyncEnumerator(cancellationToken);
        Exception? failure = null;
        try
        {
            while (true)
            {
                TRow row;
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!await iterator.MoveNextAsync().ConfigureAwait(false))
                    {
                        break;
                    }
                    cancellationToken.ThrowIfCancellationRequested();
                    row = iterator.Current;
                    if (row is null && iterator is IAsyncEnumerator<ITestDataReference>)
                    {
                        throw TestDataRowResolver.NullReferenceRow();
                    }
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
                await iterator.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (failure is not null)
            {
                TestDataExpander.HandleDisposalFailure(failure, ex, cancellationToken);
            }
        }
    }

    public static IAsyncEnumerable<object?> FromTaskAsync<TRows>(
        Task<TRows> source,
        CancellationToken cancellationToken)
        where TRows : IEnumerable =>
        TrackAndStream(source, static rows => rows, cancellationToken);

    // A converter, not a second type parameter: C# cannot infer one type argument while the other is written.
    public static IAsyncEnumerable<object?> FromTaskAsync<TRows>(
        Task<TRows> source,
        Func<TRows, IEnumerable<object?>?> reader,
        CancellationToken cancellationToken) =>
        TrackAndStream(source, reader, cancellationToken);

    private static IAsyncEnumerable<object?> TrackAndStream<TRows>(
        Task<TRows> source, Func<TRows, IEnumerable?> reader, CancellationToken cancellationToken)
    {
        // The task already runs, and cancellation can win before the first MoveNextAsync.
        if (source is not null)
        {
            DiscoveryCancellation.Track(source, cancellationToken);
        }
        return StreamAsync(source!, reader, cancellationToken);
    }

    private static async IAsyncEnumerable<object?> StreamAsync<TRows>(
        Task<TRows> source,
        Func<TRows, IEnumerable?> reader,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(reader);

        // The member takes no token, so only WaitAsync can end the wait on cancellation.
        TRows rows;
        try
        {
            rows = await source.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Cancellation can win the wait while the task goes on and faults later with nobody holding it.
            if (!source.IsCompletedSuccessfully)
            {
                AbandonedWork.Observe(source);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var readRows = rows is null ? null : reader(rows);

        if (readRows is null)
        {
            throw new InvalidOperationException(
                "An asynchronous test data source completed with a null collection.");
        }

        foreach (var row in TestDataExpander.ReadRows(readRows, cancellationToken))
        {
            yield return row;
        }
    }
}
