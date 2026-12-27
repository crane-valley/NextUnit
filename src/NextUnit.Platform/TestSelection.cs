using NextUnit.Internal;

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
        var uid = test.DeferredGroupUid ?? test.Id.Value;
        if (string.IsNullOrWhiteSpace(uid) || uid.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029'))
        {
            return SelectionKind.Unavailable;
        }

        if (test.DeferredGroupUid is not null || test.DeferredDataSource is not null)
        {
            return SelectionKind.DeferredGroup;
        }

        if (test.TestMethod is null && test.TestMethodWithArguments is null)
        {
            return SelectionKind.Unavailable;
        }

        if (test.IsKeyedRow)
        {
            return SelectionKind.KeyedRow;
        }

        return test.Arguments is null && test.TestMethodWithArguments is null
            ? SelectionKind.Test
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

        if (match is null)
        {
            throw new InvalidOperationException("Replay UID is missing or filtered out. Rediscover the test.");
        }

        if (match.IsSkipped)
        {
            throw new InvalidOperationException("Replay target is statically skipped. Check its skip conditions.");
        }

        var kind = Kind(match);
        if (kind == SelectionKind.Unavailable)
        {
            throw new InvalidOperationException("Replay target has no test invoker. Check the test registration.");
        }

        if (kind is SelectionKind.Position or SelectionKind.DeferredGroup)
        {
            throw new InvalidOperationException(
                "Replay needs one stable test or row. Use TestDataRow.Key or [KeyedData], or rediscover and select the current position or group with --filter-uid.");
        }

        return match;
    }
}
