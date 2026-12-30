using System.Runtime.CompilerServices;
using NextUnit.Shared;

namespace NextUnit;

/// <summary>
/// Provides data and optional metadata for one test case produced by a data source.
/// </summary>
public interface ITestDataRow
{
    /// <summary>
    /// Gets the untyped data value supplied to the test method.
    /// </summary>
    public object? Data { get; }

    /// <summary>
    /// Gets the display name override for this test case.
    /// </summary>
    public string? DisplayName { get; }

    /// <summary>
    /// Gets the categories added to this test case.
    /// </summary>
    public IReadOnlyList<string> Categories { get; }

    /// <summary>
    /// Gets the tags added to this test case.
    /// </summary>
    public IReadOnlyList<string> Tags { get; }

    /// <summary>
    /// Gets the reason this test case should be skipped.
    /// </summary>
    public string? SkipReason { get; }
}

internal interface IKeyedTestDataRow
{
    public string? Key { get; }
}

/// <summary>
/// Provides strongly typed data and optional metadata for one test case.
/// </summary>
/// <typeparam name="T">The data type. Tuples are expanded across test method parameters.</typeparam>
public sealed class TestDataRow<T> : ITestDataRow, IKeyedTestDataRow
{
    private readonly string? _key;

    /// <summary>
    /// Initializes a new instance of the <see cref="TestDataRow{T}"/> class.
    /// </summary>
    /// <param name="data">The data supplied to the test method.</param>
    /// <param name="displayName">An optional display name override.</param>
    /// <param name="categories">Optional categories added to the test case.</param>
    /// <param name="tags">Optional tags added to the test case.</param>
    /// <param name="skipReason">An optional reason to skip this test case.</param>
    public TestDataRow(
        T data,
        string? displayName = null,
        IEnumerable<string>? categories = null,
        IEnumerable<string>? tags = null,
        string? skipReason = null)
    {
        Data = data;
        DisplayName = TestDataRowMetadata.ValidateOptionalText(displayName, nameof(displayName));
        Categories = TestDataRowMetadata.ValidateLabels(categories, nameof(categories));
        Tags = TestDataRowMetadata.ValidateLabels(tags, nameof(tags));
        SkipReason = TestDataRowMetadata.ValidateOptionalText(skipReason, nameof(skipReason));
    }

    /// <summary>
    /// Gets the strongly typed data supplied to the test method.
    /// </summary>
    public T Data { get; }

    /// <summary>
    /// Gets or initializes the stable, case-sensitive key used instead of the row position in the test UID.
    /// </summary>
    /// <remarks>
    /// Keys must be unique in the source and public. They appear in reports even when values are hidden.
    /// Leave this unset for positional selection.
    /// </remarks>
    /// <exception cref="ArgumentException">A non-null key is not 1 to 64 ASCII letters, digits, underscores or hyphens.</exception>
    public string? Key
    {
        get => _key;
        init => _key = value is null ? null : TestDataRowMetadata.ValidateIdentity(value, nameof(value));
    }

    /// <inheritdoc />
    public string? DisplayName { get; }

    /// <inheritdoc />
    public IReadOnlyList<string> Categories { get; }

    /// <inheritdoc />
    public IReadOnlyList<string> Tags { get; }

    /// <inheritdoc />
    public string? SkipReason { get; }

    object? ITestDataRow.Data => Data;
}

internal static class TestDataRowMetadata
{
    public static string ValidateIdentity(string value, string parameterName)
    {
        ArgumentNullException.ThrowIfNull(value, parameterName);
        if (!TestDataKey.IsValid(value))
        {
            throw new ArgumentException("Use 1 to 64 ASCII letters, digits, underscores or hyphens.", parameterName);
        }
        return value;
    }

    public static string? ValidateOptionalText(string? value, string parameterName)
    {
        if (value is not null && string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("The value cannot be empty or whitespace.", parameterName);
        }

        return value;
    }

    public static IReadOnlyList<string> ValidateLabels(
        IEnumerable<string>? values,
        string parameterName)
    {
        if (values is null)
        {
            return Array.Empty<string>();
        }

        var result = new LabelBuilder();
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException(
                    "Labels cannot contain null, empty, or whitespace values.",
                    parameterName);
            }

            result.Add(value);
        }

        return result.Finish();
    }

    public static IReadOnlyList<string> MergeLabels(
        IReadOnlyList<string> testLabels,
        IReadOnlyList<string> rowLabels)
    {
        if (rowLabels.Count == 0)
        {
            return testLabels;
        }

        // Custom lists can run user code. Preserve their enumeration and exception behavior.
        if (testLabels is not string[] test || rowLabels is not string[] row)
        {
            return testLabels.Concat(rowLabels).Distinct(StringComparer.Ordinal).ToArray();
        }

        var result = new LabelBuilder();
        foreach (var label in test)
        {
            result.Add(label);
        }
        foreach (var label in row)
        {
            result.Add(label);
        }
        return result.Finish();
    }

    private const int InlineCapacity = 8;

    [InlineArray(InlineCapacity)]
    private struct LabelBuffer
    {
        private string _first;
    }

    private struct LabelBuilder
    {
        private const int SmallSetLimit = 32;
        private const int MaxCachedCapacity = 4096;
        private const int MaxCapacityPerLabel = 4;
        private static HashSet<string>? _smallIndex;
        private static HashSet<string>? _largeIndex;

        private LabelBuffer _buffer;
        private int _count;
        private HashSet<string>? _seen;
        private List<string>? _ordered;

        public void Add(string label)
        {
            if (_seen is null)
            {
                if (_buffer[.._count].Contains(label))
                {
                    return;
                }
                if (_count < InlineCapacity)
                {
                    _buffer[_count++] = label;
                    return;
                }
            }

            AddIndexed(label);
        }

        private void AddIndexed(string label)
        {
            if (_seen is null)
            {
                _seen = Take(ref _smallIndex) ?? new HashSet<string>(InlineCapacity * 2, StringComparer.Ordinal);
                _ordered = new List<string>(InlineCapacity * 2);
                foreach (var item in _buffer)
                {
                    _seen.Add(item);
                    _ordered.Add(item);
                }
            }

            if (_seen.Add(label))
            {
                _ordered!.Add(label);

                // Use the distinct count so small iterators and duplicate-heavy rows leave the large table alone.
                if (_seen.Count == SmallSetLimit + 1 && Take(ref _largeIndex) is { } large)
                {
                    foreach (var item in _ordered)
                    {
                        large.Add(item);
                    }
                    var small = _seen;
                    _seen = large;
                    Return(ref _smallIndex, small);
                }
            }
        }

        private static HashSet<string>? Take(ref HashSet<string>? slot) =>
            Volatile.Read(ref slot) is null ? null : Interlocked.Exchange(ref slot, null);

        private static void Return(ref HashSet<string>? slot, HashSet<string> index)
        {
            index.Clear();
            Interlocked.CompareExchange(ref slot, index, null);
        }

        public string[] Finish()
        {
            if (_ordered is null)
            {
                return _buffer[.._count].ToArray();
            }

            var index = _seen!;
            _seen = null;
            if (index.Count <= SmallSetLimit)
            {
                Return(ref _smallIndex, index);
            }
            else if (index.Capacity <= MaxCachedCapacity && index.Capacity <= MaxCapacityPerLabel * index.Count)
            {
                // Clear touches every bucket, even if this row used only a few.
                Return(ref _largeIndex, index);
            }
            return _ordered.ToArray();
        }
    }
}
