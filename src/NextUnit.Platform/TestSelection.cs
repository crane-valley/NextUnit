using NextUnit.Internal;
using NextUnit.Shared;

namespace NextUnit.Platform;

internal enum SelectionKind
{
    Test,
    KeyedRow,
    Position,
    DeferredGroup,
    Unavailable
}

internal static class TestSelection
{
    public static SelectionKind Kind(TestCaseDescriptor test)
    {
        if (test.DeferredGroupUid is not null || test.DeferredDataSource is not null)
        {
            return SelectionKind.DeferredGroup;
        }

        if (test.TestMethod is null && test.TestMethodWithArguments is null)
        {
            return SelectionKind.Unavailable;
        }

        if (test.Arguments is null)
        {
            return SelectionKind.Test;
        }

        // The generator and runtime expanders put the public key immediately before an optional repeat.
        var id = test.Id.Value.AsSpan();
        if (test.RepeatIndex is not null && id.LastIndexOf('#') is var repeat && repeat >= 0)
        {
            id = id[..repeat];
        }

        var bracket = id.LastIndexOf('[');
        return bracket >= 0 && id[bracket..].StartsWith("[key-", StringComparison.Ordinal)
            && id[^1] == ']' && TestDataKey.IsValid(id[(bracket + 5)..^1].ToString())
            ? SelectionKind.KeyedRow
            : SelectionKind.Position;
    }

    public static TestCaseDescriptor RequireReplay(IReadOnlyList<TestCaseDescriptor> cases, string uid)
    {
        TestCaseDescriptor? match = null;
        foreach (var candidate in cases)
        {
            if (candidate.Id.Value != uid)
            {
                continue;
            }

            if (match is not null)
            {
                throw new InvalidOperationException("Replay UID is ambiguous. Select a unique test or key.");
            }

            match = candidate;
        }

        if (match is null || match.IsSkipped)
        {
            throw new InvalidOperationException("Replay UID is missing, filtered out or skipped. Rediscover the test.");
        }

        if (Kind(match) is not (SelectionKind.Test or SelectionKind.KeyedRow))
        {
            throw new InvalidOperationException(
                "Replay needs one stable test or row. Use TestDataRow.Key or [KeyedData], or rediscover and select the current position or group with --filter-uid.");
        }

        return match;
    }
}
