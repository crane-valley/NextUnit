namespace NextUnit.Internal;

/// <summary>
/// A run-wide hint for eager row expansion. The host still validates the complete selection.
/// </summary>
internal sealed class ReplayRowSelection
{
    private readonly HashSet<string> _uids = new(StringComparer.Ordinal);
    private readonly HashSet<string>? _repeatedRows;
    private readonly bool _skipUserFormatting;

    public ReplayRowSelection(IEnumerable<string> uids, bool skipUserFormatting)
    {
        _skipUserFormatting = skipUserFormatting;
        foreach (var uid in uids)
        {
            _uids.Add(uid);
            // Only a prefilter. A noncanonical suffix such as #01 must never select #1.
            var separator = uid.LastIndexOf('#');
            if (separator > 0)
            {
                (_repeatedRows ??= new(StringComparer.Ordinal)).Add(uid[..separator]);
            }
        }
    }

    public bool Includes(string uid) => _uids.Contains(uid);

    public bool IncludesRepeatOf(string rowId) => _repeatedRows?.Contains(rowId) == true;

    public bool CanSkip(TestCaseSeed seed, in ResolvedTestDataRow row)
    {
        // Custom label lists can run code or throw while merging or filtering, even in shared mode.
        if (seed.Categories is not string[] || seed.Tags is not string[] ||
            row.Categories is not string[] || row.Tags is not string[])
        {
            return false;
        }

        if (DiagnosticPolicy.Structural || _skipUserFormatting || row.DisplayName is not null)
        {
            return true;
        }

        // A formatter, ToString or collection preview can affect subsequent rows of this same source.
        if (seed.DisplayNameFormatterType is not null)
        {
            return false;
        }

        foreach (var argument in row.Arguments)
        {
            if (argument is not (null or string or decimal) && !argument.GetType().IsPrimitive)
            {
                return false;
            }
        }
        return true;
    }
}
