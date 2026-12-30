using System.Collections;

namespace NextUnit.Internal;

/// <summary>
/// Bridges a generated synchronous <c>[TestData]</c> member to the untyped row sequence the
/// expander consumes, reading it through one named element interface.
/// </summary>
/// <remarks>
/// The expander reads a provider's result as the non-generic <see cref="System.Collections.IEnumerable"/>,
/// which dispatches to whichever <c>GetEnumerator</c> the source type maps that interface to. A
/// source implementing <see cref="IEnumerable{T}"/> more than once therefore yielded the rows of an
/// arm nothing had validated, and no cast at the reading end can change that: the value arrives as
/// <see cref="object"/> and is re-read virtually. The arm has to be chosen where a type argument can
/// still be written, which is the generated call site.
/// <para>
/// The generator uses this for ambiguous sources and reference indexes. The latter must use
/// the typed enumerator even when only one generic interface is present.
/// </para>
/// </remarks>
public static class DataSourceAdapter
{
    /// <summary>
    /// Reads the rows of a synchronous data source member as <typeparamref name="TRow"/>.
    /// </summary>
    /// <typeparam name="TRow">The row type the member is read through.</typeparam>
    /// <param name="source">The data source member's return value.</param>
    /// <returns>
    /// The rows of <paramref name="source"/> as untyped values, or <see langword="null"/> when the
    /// member returned <see langword="null"/>.
    /// </returns>
    /// <remarks>
    /// Preserve null so the expander can name the failing source without invoking it again.
    /// </remarks>
    public static IEnumerable<object?>? FromEnumerable<TRow>(IEnumerable<TRow>? source) =>
        source is null ? null : new TypedRows<TRow>(source);

    // Forward MoveNext and Dispose separately. A foreach iterator would replace a read failure
    // with a disposal failure before the expander could record both.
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
