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
    private const string PositionCode = "NEXTUNIT-POSITIONAL-UID";

    public const string PositionAdvice = "Position only: a different input can pass after reordering. "
        + "Rediscover and check the order before using --filter-uid with --nextunit-allow-positional. "
        + "For stable replay, use a public key with --nextunit-replay.";

    internal const string SharedPositionError = PositionCode + ": Blocked positional --filter-uid. " + PositionAdvice;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1032",
        Justification = "Shared selection errors must never accept caller-supplied messages or inner exceptions.")]
    internal sealed class SharedPositionException() : InvalidOperationException(SharedPositionError);

    public static SelectionKind Kind(TestCaseDescriptor test) =>
        IsUsableUid(test.DeferredGroupUid ?? test.Id.Value) ? Classify(test) : SelectionKind.Unavailable;

    private static SelectionKind Classify(TestCaseDescriptor test)
    {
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
        List<string>? positions = null;
        var count = 0;
        foreach (var test in cases)
        {
            var uid = test.Id.Value;
            // A UID that cannot safely be printed can still match the raw request.
            if (!uids.Contains(uid) || Classify(test) != SelectionKind.Position)
            {
                continue;
            }

            if (DiagnosticPolicy.Shared)
            {
                throw new SharedPositionException();
            }

            if (++count <= 3)
            {
                (positions ??= []).Add(uid.Length <= 256 && IsUsableUid(uid) ? uid : "(UID omitted)");
            }
        }

        if (positions is null)
        {
            return;
        }

        var more = count > positions.Count ? $" (+{count - positions.Count} more)" : "";
        var warning = $"{PositionCode}: --filter-uid selects by position: {string.Join(", ", positions)}{more}. "
            + "A different input can pass after reordering. Use TestDataRow.Key or [KeyedData] with --nextunit-replay.";
        if (guard)
        {
            throw new InvalidOperationException(warning
                + " To run the current positions, rediscover, check the order and add --nextunit-allow-positional.");
        }

        Diagnostics.SafeWriteError("[NextUnit] Warning: " + warning);
    }

    internal static bool IsUsableUid(string uid)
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

    public static TestCaseDescriptor? FindStaticTarget(IGeneratedTestRegistry registry, string uid)
    {
        // Runtime rows and deferred groups always include a colon. A static hit alone cannot
        // rule out a collision in that namespace until the providers have been expanded.
        if (uid.Contains(':') || (registry.TestDataDescriptors.Count == 0
            && registry.ClassDataSourceDescriptors.Count == 0 && registry.CombinedDataSourceDescriptors.Count == 0))
        {
            return null;
        }

        var match = FindUnique(registry.TestCases, uid, out _);
        return match is { IsSkipped: false, Dependencies.Count: 0, DependencyInfos.Count: 0 }
            && Kind(match) is SelectionKind.Test or SelectionKind.KeyedRow ? match : null;
    }

    private static TestCaseDescriptor? FindUnique(IReadOnlyList<TestCaseDescriptor> cases, string uid, out bool ambiguous)
    {
        ambiguous = false;
        TestCaseDescriptor? match = null;
        foreach (var candidate in cases)
        {
            if (candidate.Id.Value != uid)
            {
                continue;
            }

            if (match is not null)
            {
                ambiguous = true;
                return null;
            }

            match = candidate;
        }

        return match;
    }

    public static TestCaseDescriptor RequireReplay(IReadOnlyList<TestCaseDescriptor> cases, string uid)
    {
        var match = FindUnique(cases, uid, out var ambiguous);
        if (ambiguous)
        {
            throw new InvalidOperationException("Replay UID is ambiguous. Select a unique test or key.");
        }

        if (match is null)
        {
            throw new InvalidOperationException("Replay UID is missing or filtered out. Rediscover the test.");
        }

        if (ReplayError(match) is { } error)
        {
            throw new InvalidOperationException(error);
        }

        return match;
    }

    public static string? ReplayError(TestCaseDescriptor match)
    {
        if (match.IsSkipped)
        {
            return "Replay target is statically skipped. Check its skip conditions.";
        }

        var kind = Kind(match);
        if (kind == SelectionKind.Unavailable)
        {
            return "Replay target has no test invoker. Check the test registration.";
        }

        if (kind is SelectionKind.Position or SelectionKind.DeferredGroup)
        {
            return "Replay needs one stable test or row. " + (kind == SelectionKind.DeferredGroup
                ? "Use --filter-uid to run the entire deferred group."
                : PositionAdvice);
        }

        return null;
    }
}
