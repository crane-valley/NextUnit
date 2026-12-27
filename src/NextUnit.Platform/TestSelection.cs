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
    public const string PositionAdvice = "Position only: a different input can pass after reordering. "
        + "Rediscover and check the order before using --filter-uid with --nextunit-allow-positional. "
        + "For stable replay, use a public key with --nextunit-replay.";

    public static SelectionKind Kind(TestCaseDescriptor test)
    {
        var uid = test.DeferredGroupUid ?? test.Id.Value;
        if (!IsUsableUid(uid))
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

    public static void CheckPositions(IReadOnlyList<TestCaseDescriptor> cases, HashSet<string> uids, bool guard)
    {
        foreach (var test in cases)
        {
            if (!uids.Contains(test.Id.Value) || Kind(test) != SelectionKind.Position)
            {
                continue;
            }

            const string warning = "--filter-uid selects a position. A different input can pass after reordering. "
                + "Use TestDataRow.Key or [KeyedData] with --nextunit-replay.";
            if (guard)
            {
                throw new InvalidOperationException(warning
                    + " To run the current position, rediscover, check the order and add --nextunit-allow-positional.");
            }

            Diagnostics.SafeWriteError("[NextUnit] Warning: " + warning);
            return;
        }
    }

    private static bool IsUsableUid(string uid)
    {
        if (string.IsNullOrWhiteSpace(uid))
        {
            return false;
        }

        for (var i = 0; i < uid.Length; i++)
        {
            if (char.IsControl(uid[i]) || uid[i] is '\u2028' or '\u2029')
            {
                return false;
            }

            // JSON replaces unpaired surrogates. That must never produce a different selector.
            if (char.IsSurrogate(uid[i]))
            {
                if (!char.IsSurrogatePair(uid, i))
                {
                    return false;
                }

                i++;
            }
        }

        return true;
    }

    // Every runtime source appends a colon to the declaration ID. This is a necessary
    // condition only: final selection still checks filters, ambiguity and row stability.
    public static bool CanProvide(string? replayUid, string baseId) =>
        replayUid is null || (replayUid.Length > baseId.Length && replayUid[baseId.Length] == ':'
            && replayUid.StartsWith(baseId, StringComparison.Ordinal));

    public static bool CanProvide(string? replayUid, TestDataDescriptor source)
    {
        if (replayUid is null)
        {
            return true;
        }

        if (!CanProvide(replayUid, source.BaseId))
        {
            return false;
        }

        var prefix = TestDataExpander.BuildRowIdPrefix(source);
        return source.DeferredEnumeration ? replayUid == prefix : HasRowPrefix(replayUid, prefix);
    }

    public static bool CanProvide(string? replayUid, ClassDataSourceDescriptor source) =>
        replayUid is null || (CanProvide(replayUid, source.BaseId)
            && HasRowPrefix(replayUid, ClassDataSourceExpander.BuildRowIdPrefix(source)));

    public static bool CanProvide(string? replayUid, CombinedDataSourceDescriptor source) =>
        replayUid is null || (CanProvide(replayUid, source.BaseId)
            && replayUid.AsSpan(source.BaseId.Length).StartsWith(CombinedDataSourceExpander.RowSuffixStart, StringComparison.Ordinal));

    private static bool HasRowPrefix(string uid, string prefix) =>
        uid.Length > prefix.Length && uid[prefix.Length] == '[' && uid.StartsWith(prefix, StringComparison.Ordinal);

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
                "Replay needs one stable test or row. Use TestDataRow.Key or [KeyedData], or rediscover the input and run its enclosing suite.");
        }

        return match;
    }
}
