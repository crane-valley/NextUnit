using System.Globalization;

namespace NextUnit.Shared;

// The generator and discovery compile this file, so their caps cannot disagree.
internal static class TestCaseExpansionPolicy
{
    public const int DefaultMaxTestCasesPerMethod = 10_000;

    // Blank means unset: MSBuild writes an empty value for every project that never set the property.
    public static bool TryResolve(string? value, out int cap, int fallbackCap = DefaultMaxTestCasesPerMethod)
    {
        cap = fallbackCap;

        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
        {
            cap = parsed;
            return true;
        }

        return false;
    }

    // A wrapped product could land back under the cap: 256^4 is 0 in 32-bit arithmetic.
    public static long MultiplyClamped(long left, long right)
    {
        if (left == 0 || right == 0)
        {
            return 0;
        }

        return left > long.MaxValue / right ? long.MaxValue : left * right;
    }

    public static long ApplyRepeat(long count, int? repeatCount) => MultiplyClamped(count, repeatCount ?? 1);
}
