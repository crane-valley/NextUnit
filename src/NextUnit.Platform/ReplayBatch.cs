using NextUnit.Internal;

namespace NextUnit.Platform;

/// <summary>
/// Checks a run-wide selection before session setup and accounts for each terminal result.
/// Discovery can overlap execution, so the requested set is never mutated after construction.
/// </summary>
internal sealed class ReplayBatch
{
    internal const string SharedDiscoveryError = "NEXTUNIT-BATCH: Could not discover the full replay selection. "
        + "Rediscover and select unique, runnable tests or keyed rows.";
    internal const string IncompleteError = "NEXTUNIT-BATCH-INCOMPLETE: Not every replay target finished. "
        + "Check for skipped tests or an interrupted run.";

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1032",
        Justification = "Shared selection errors must never accept caller-supplied messages or inner exceptions.")]
    internal sealed class SharedSelectionException() : InvalidOperationException(SharedDiscoveryError);

    private readonly Dictionary<string, int> _requested = new(StringComparer.Ordinal);
    private readonly List<string> _sourceUids = [];
    private readonly Lock _gate = new();
    private HashSet<string>? _remaining;
    private bool _finished;
    private bool _rejected;

    public ReplayBatch(string[] uids)
    {
        for (var i = 0; i < uids.Length; i++)
        {
            var uid = uids[i];
            if (!TestSelection.IsUsableUid(uid))
            {
                throw new ArgumentException($"--nextunit-replay-batch argument {i + 1} requires a non-empty, printable UID.");
            }

            if (!_requested.TryAdd(uid, i))
            {
                throw new ArgumentException($"--nextunit-replay-batch arguments {_requested[uid] + 1} and {i + 1} are duplicates.");
            }

            if (uid.Contains(':'))
            {
                _sourceUids.Add(uid);
            }
        }

        _sourceUids.Sort(StringComparer.Ordinal);
    }

    public ReplayRowSelection? CreateRowSelection(bool skipFormatting) =>
        _sourceUids.Count == 0 ? null : new ReplayRowSelection(_sourceUids, skipFormatting);

    public bool CanProvide<T>(string baseId, T source, Func<string?, T, bool> matches)
    {
        if (_sourceUids.Count == 0)
        {
            return false;
        }

        // Runtime UIDs with this declaration form a contiguous range in ordinal order.
        var prefix = baseId + ":";
        var start = _sourceUids.BinarySearch(prefix, StringComparer.Ordinal);
        for (var i = start < 0 ? ~start : start; i < _sourceUids.Count; i++)
        {
            var uid = _sourceUids[i];
            if (!uid.StartsWith(prefix, StringComparison.Ordinal))
            {
                break;
            }

            if (matches(uid, source))
            {
                return true;
            }
        }

        return false;
    }

    public List<TestCaseDescriptor> Select(IReadOnlyList<TestCaseDescriptor> cases)
    {
        var matches = new TestCaseDescriptor?[_requested.Count];
        HashSet<int>? ambiguous = null;
        var selected = new List<TestCaseDescriptor>(_requested.Count);
        foreach (var candidate in cases)
        {
            if (!_requested.TryGetValue(candidate.Id.Value, out var index))
            {
                continue;
            }

            if (matches[index] is not null)
            {
                (ambiguous ??= []).Add(index);
                continue;
            }

            matches[index] = candidate;
            selected.Add(candidate);
        }

        ValidateArguments(i => matches[i] switch
        {
            null => "A replay UID is missing or filtered out. Rediscover the tests.",
            _ when ambiguous?.Contains(i) == true => "A replay UID is ambiguous. Select unique tests or keys.",
            { } match => TestSelection.ReplayError(match)
        });

        // Use the scheduler's own matching rules, including prerequisites with expanded rows.
        if (selected.Exists(static test => test.Dependencies.Count > 0))
        {
            try
            {
                _ = DependencyGraph.Build(selected);
            }
            catch (MissingDependencyException ex)
            {
                ValidateArguments(i => ex.Errors.ContainsKey(matches[i]!.Id)
                    ? "Include the missing prerequisite in the batch." : null);
                throw;
            }
        }

        return selected;
    }

    private void ValidateArguments(Func<int, string?> errorAt)
    {
        List<string>? problems = null;
        var count = 0;
        for (var i = 0; i < _requested.Count; i++)
        {
            if (errorAt(i) is not { } error)
            {
                continue;
            }

            if (DiagnosticPolicy.Shared)
            {
                throw new SharedSelectionException();
            }

            if (++count <= 3)
            {
                (problems ??= []).Add($"Argument {i + 1}: {error}");
            }
        }

        if (problems is not null)
        {
            var more = count > problems.Count ? $" (+{count - problems.Count} more)" : "";
            throw new InvalidOperationException(string.Join(" ", problems) + more);
        }
    }

    public void RequireIncluded(HashSet<string> ids)
    {
        if (!_requested.Keys.All(ids.Contains))
        {
            throw new InvalidOperationException("The request filter excludes a replay target.");
        }
    }

    public void BeginRun()
    {
        lock (_gate)
        {
            if (_remaining is not null)
            {
                _rejected = true;
                throw new InvalidOperationException("A replay batch requires a single run request.");
            }

            _remaining = new HashSet<string>(_requested.Keys, StringComparer.Ordinal);
        }
    }

    public void RecordResult(string uid)
    {
        // Class and assembly cleanup failures are published as separate error nodes.
        if (!_requested.ContainsKey(uid))
        {
            return;
        }

        lock (_gate)
        {
            if (_remaining?.Remove(uid) != true)
            {
                _rejected = true;
                throw new InvalidOperationException("Unexpected or duplicate replay result.");
            }
        }
    }

    public void FinishRun(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _finished = !cancellationToken.IsCancellationRequested && _remaining is { Count: 0 };
        }
    }

    public bool IsComplete
    {
        get
        {
            lock (_gate)
            {
                return _finished && !_rejected;
            }
        }
    }
}
