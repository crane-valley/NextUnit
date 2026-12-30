using System.Globalization;

namespace NextUnit.Internal;

internal sealed class SourceCaseBudget
{
    private const string Variable = "NEXTUNIT_MAX_SOURCE_CASES";
    private readonly string _sourceId;
    private readonly int _limit;
    private int _remainingRows;

    private SourceCaseBudget(string sourceId, int limit, int repeats)
    {
        _sourceId = sourceId;
        _limit = limit;
        // Dividing up front avoids overflowing rows * repeats.
        _remainingRows = limit / repeats;
    }

    internal sealed class Settings
    {
        private int? _cases;

        public SourceCaseBudget? For(string sourceId, int? repeatCount)
        {
            int limit = _cases ??= ReadLimit();
            return limit == 0 ? null : new SourceCaseBudget(sourceId, limit, repeatCount ?? 1);
        }

        private static int ReadLimit()
        {
            string? value = Environment.GetEnvironmentVariable(Variable);
            if (string.IsNullOrEmpty(value))
            {
                return 0;
            }
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var limit) || limit <= 0)
            {
                throw new InvalidOperationException($"{Variable} must be a positive 32-bit integer.");
            }
            return limit;
        }
    }

    public void AcceptRow()
    {
        if (_remainingRows == 0)
        {
            throw new InvalidOperationException(string.Create(
                CultureInfo.InvariantCulture,
                $"Expansion of '{_sourceId}' would exceed {Variable}={_limit} after repeats. Reduce the rows or [Repeat] count, or raise the source limit."));
        }
        _remainingRows--;
    }
}
