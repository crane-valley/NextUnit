using System.Text;

namespace NextUnit.Shared;

/// <summary>
/// Expands the original template identically during source generation and runtime discovery.
/// Braces in argument text are data and must never select another argument.
/// </summary>
internal static class DisplayNameTemplate
{
    public static string Format<T>(string template, T arguments, int count, Func<T, int, string> formatArgument)
    {
        StringBuilder? result = null;
        Dictionary<int, string>? formatted = null;
        int start = 0;
        for (int pos = 0; pos < template.Length; pos++)
        {
            if (template[pos] != '{' || !TryReadIndex(template, pos + 1, count, out int index, out int end))
            {
                continue;
            }

            result ??= new StringBuilder(template.Length);
            result.Append(template, start, pos - start);
            if (formatted is null || !formatted.TryGetValue(index, out var value))
            {
                value = formatArgument(arguments, index);
                if (template.IndexOf('{', end + 1) >= 0)
                {
                    (formatted ??= [])[index] = value;
                }
            }
            result.Append(value);
            pos = end;
            start = end + 1;
        }
        return result is null ? template : result.Append(template, start, template.Length - start).ToString();
    }

    private static bool TryReadIndex(string template, int start, int count, out int index, out int end)
    {
        index = 0;
        end = start;
        while (end < template.Length && template[end] is >= '0' and <= '9')
        {
            int digit = template[end] - '0';
            if (index > (int.MaxValue - digit) / 10)
            {
                return false;
            }
            index = index * 10 + digit;
            end++;
        }
        return end > start && end < template.Length && template[end] == '}' &&
            (end == start + 1 || template[start] != '0') && index < count;
    }
}
