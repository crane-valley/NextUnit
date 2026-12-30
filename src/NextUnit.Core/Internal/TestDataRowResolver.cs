using System.Collections;
using System.Runtime.CompilerServices;

namespace NextUnit.Internal;

internal readonly record struct ResolvedTestDataRow(
    object?[] Arguments,
    string? DisplayName,
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> Tags,
    string? SkipReason,
    string? Key = null,
    ITestDataReference? Reference = null)
{
    internal RowCaseIds GetCaseIds(
        string prefix, int index, ref HashSet<string>? keys, int? repeatCount,
        TestCaseSeed seed, ReplayRowSelection? replay)
    {
        // Validate every key, including duplicates after the last requested row.
        var id = CreateId(prefix, index, ref keys);
        return new RowCaseIds(id, repeatCount, replay?.CanSkip(seed, this) == true ? replay : null);
    }

    private string CreateId(string prefix, int index, ref HashSet<string>? keys)
    {
        if (Key is null)
        {
            return $"{prefix}[{index}]";
        }

        if (!(keys ??= new(StringComparer.Ordinal)).Add(Key))
        {
            throw new InvalidOperationException($"Duplicate test data key '{Key}' in source '{prefix}'.");
        }

        return Reference is null
            ? $"{prefix}[key-{Key}]"
            : $"{prefix}{TestDataRequest.SuffixStart}{Key}.{Reference.Version}]";
    }
}

// A value-type cursor keeps class discovery lazy without allocating an iterator for each row.
internal struct RowCaseIds(string rowId, int? repeatCount, ReplayRowSelection? replay)
{
    private int _next;

    public bool TryTake(CancellationToken cancellationToken, out string id, out int? repeatIndex)
    {
        if (repeatCount is not { } count)
        {
            id = rowId;
            repeatIndex = null;
            return _next++ == 0 && (replay is null || replay.Includes(id));
        }

        if (replay is null || replay.IncludesRepeatOf(rowId))
        {
            while (_next < count)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // [Repeat(1)] still adds #0, just as in the generated registry.
                id = $"{rowId}#{_next}";
                repeatIndex = _next++;
                if (replay is null || replay.Includes(id))
                {
                    return true;
                }
            }
        }

        id = string.Empty;
        repeatIndex = null;
        return false;
    }
}

internal static class TestDataRowResolver
{
    internal static InvalidOperationException NullReferenceRow() =>
        new("The test data index contains a null reference. Each entry requires a key and version.");

    public static ResolvedTestDataRow Resolve(object? dataRow)
    {
        if (dataRow is ITestDataReference reference)
        {
            return new ResolvedTestDataRow(
                [], reference.DisplayName, reference.Categories, reference.Tags,
                reference.SkipReason, reference.Key, reference);
        }

        if (dataRow is not ITestDataRow typedRow)
        {
            return new ResolvedTestDataRow(
                ConvertToObjectArray(dataRow),
                null,
                Array.Empty<string>(),
                Array.Empty<string>(),
                null);
        }

        return new ResolvedTestDataRow(
            ConvertTypedDataToObjectArray(typedRow.Data),
            DiagnosticPolicy.Structural ? null : typedRow.DisplayName,
            typedRow.Categories,
            typedRow.Tags,
            typedRow.SkipReason,
            (typedRow as IKeyedTestDataRow)?.Key);
    }

    public static IReadOnlyList<string> MergeLabels(
        IReadOnlyList<string> testLabels,
        IReadOnlyList<string> rowLabels)
    {
        if (rowLabels.Count == 0)
        {
            return testLabels;
        }

        return testLabels
            .Concat(rowLabels)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static object?[] ConvertToObjectArray(object? data)
    {
        return data switch
        {
            null => [],
            object?[] array => [.. array],
            ITuple tuple => ConvertTuple(tuple),
            string text => [text],
            IEnumerable enumerable => enumerable.Cast<object?>().ToArray(),
            _ => [data]
        };
    }

    internal static object?[] ConvertTypedDataToObjectArray(object? data)
    {
        return data switch
        {
            object?[] array => [.. array],
            ITuple tuple => ConvertTuple(tuple),
            _ => [data]
        };
    }

    private static object?[] ConvertTuple(ITuple tuple)
    {
        var arguments = new object?[tuple.Length];
        for (var i = 0; i < tuple.Length; i++)
        {
            arguments[i] = tuple[i];
        }

        return arguments;
    }
}
