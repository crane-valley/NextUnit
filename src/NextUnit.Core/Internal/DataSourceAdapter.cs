using System.Collections;

namespace NextUnit.Internal;

// The expander reads the non-generic IEnumerable. Naming TRow selects the enumerator when a source
// implements IEnumerable<T> more than once.
public static class DataSourceAdapter
{
    public static IEnumerable<object?>? FromEnumerable<TRow>(IEnumerable<TRow>? source) =>
        source is null ? null : new TypedRows<TRow>(source);

    // A foreach iterator would replace a read failure with the disposal failure.
    private sealed class TypedRows<TRow>(IEnumerable<TRow> source) : IEnumerable<object?>
    {
        public IEnumerator<object?> GetEnumerator() => new TypedEnumerator<TRow>(
            source.GetEnumerator() ?? throw new InvalidOperationException("The data source returned a null enumerator."));
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    internal interface ITypedEnumerator
    {
        public IEnumerator Inner { get; }
    }

    private sealed class TypedEnumerator<TRow>(IEnumerator<TRow> iterator) : IEnumerator<object?>, ITypedEnumerator
    {
        public IEnumerator Inner => iterator;
        public object? Current
        {
            get
            {
                var row = iterator.Current;
                if (row is null && iterator is IEnumerator<ITestDataReference>)
                {
                    throw TestDataRowResolver.NullReferenceRow();
                }
                return row;
            }
        }

        public bool MoveNext() => iterator.MoveNext();
        public void Reset() => throw new NotSupportedException();
        public void Dispose() => iterator.Dispose();
    }
}
