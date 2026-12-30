using System.Globalization;
using System.Text;

namespace ClassLibrary.Sample;

public static class StringHelpers
{
    public static string Reverse(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return input;
        }

        var starts = StringInfo.ParseCombiningCharacters(input);
        var result = new StringBuilder(input.Length);
        var end = input.Length;
        for (var i = starts.Length - 1; i >= 0; i--)
        {
            result.Append(input, starts[i], end - starts[i]);
            end = starts[i];
        }

        return result.ToString();
    }

    public static bool IsPalindrome(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return true;
        }

        string normalized = input.Replace(" ", "").ToLowerInvariant();
        return normalized == Reverse(normalized);
    }

    public static int CountWords(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return 0;
        }

        return input.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
    }

    public static string Truncate(string input, int maxLength, string suffix = "...")
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        if (string.IsNullOrEmpty(input) || input.Length <= maxLength)
        {
            return input;
        }

        var starts = StringInfo.ParseCombiningCharacters(input);
        return starts.Length <= maxLength ? input : input[..starts[maxLength]] + suffix;
    }
}
