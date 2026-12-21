using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;

namespace NextUnit.Internal;

/// <summary>
/// Provides utilities for generating rich, developer-friendly assertion failure messages.
/// </summary>
internal static class AssertionMessageFormatter
{
    private const int ContextBefore = 20;
    private const int ContextAfter = 40;
    private const int MaxDisplayedDifferences = 10;
    private const int MaxDisplayedProperties = 5;
    private const int MaxDisplayedCollectionItems = 10;
    private const int MaxShortStringLength = 100;

    /// <summary>
    /// Formats a string comparison failure with visual diff highlighting.
    /// </summary>
    public static string FormatStringDifference(string? expected, string? actual)
    {
        if (expected == null && actual == null)
        {
            return "Both strings are null";
        }

        if (expected == null)
        {
            return $"Expected: <null>; Actual: \"{actual}\"";
        }

        if (actual == null)
        {
            return $"Expected: \"{expected}\"; Actual: <null>";
        }

        // If strings are equal, this shouldn't be called, but handle it anyway
        if (expected == actual)
        {
            return $"Strings are equal: \"{expected}\"";
        }

        var sb = new StringBuilder();
        sb.AppendLine("String assertion failed:");
        sb.AppendLine($"Expected length: {expected.Length}");
        sb.AppendLine($"Actual length:   {actual.Length}");

        // Find first difference
        int firstDiff = FindFirstDifference(expected, actual);
        if (firstDiff >= 0)
        {
            sb.AppendLine($"First difference at index {firstDiff}:");

            // Show context around the difference
            int contextStart = Math.Max(0, firstDiff - ContextBefore);
            int contextEnd = Math.Min(Math.Max(expected.Length, actual.Length), firstDiff + ContextAfter);

            if (contextStart > 0)
            {
                sb.Append("...");
            }

            sb.AppendLine();
            sb.Append("Expected: ");
            AppendStringWithHighlight(sb, expected, contextStart, contextEnd, firstDiff);
            sb.AppendLine();

            sb.Append("Actual:   ");
            AppendStringWithHighlight(sb, actual, contextStart, contextEnd, firstDiff);
            sb.AppendLine();

            if (contextEnd < Math.Max(expected.Length, actual.Length))
            {
                sb.AppendLine("...");
            }
        }

        // Show the full strings if they're short
        if (expected.Length <= MaxShortStringLength && actual.Length <= MaxShortStringLength)
        {
            sb.AppendLine();
            sb.AppendLine($"Expected: \"{expected}\"");
            sb.AppendLine($"Actual:   \"{actual}\"");
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Compares in one pass, keeping only the items and differences a diagnostic can display.
    /// </summary>
    public static string? CompareCollections(IEnumerable expected, IEnumerable actual, string? message)
    {
        using var left = expected.Cast<object?>().GetEnumerator();
        using var right = actual.Cast<object?>().GetEnumerator();
        var expectedCount = 0;
        var actualCount = 0;
        var differenceCount = 0;
        var expectedItems = new List<object?>();
        var actualItems = new List<object?>();
        StringBuilder? details = null;
        // A lazy sequence may throw or never end after a mismatch. Only arrays can
        // provide further differences without running more user enumeration code.
        var scanArrays = expected is Array && actual is Array;
        var partial = false;
        var hasLeft = true;
        var hasRight = true;
        for (var index = 0; ; index++)
        {
            if (details is not null && (!scanArrays || index >= 1024))
            {
                partial = true;
                break;
            }
            hasLeft = hasLeft && left.MoveNext();
            hasRight = hasRight && right.MoveNext();
            if (!hasLeft && !hasRight)
            {
                break;
            }

            var x = hasLeft ? left.Current : null;
            var y = hasRight ? right.Current : null;
            if (hasLeft)
            {
                expectedCount++;
            }
            if (hasRight)
            {
                actualCount++;
            }
            if (index < MaxDisplayedCollectionItems && message is null)
            {
                if (hasLeft)
                {
                    expectedItems.Add(x);
                }
                if (hasRight)
                {
                    actualItems.Add(y);
                }
            }

            try
            {
                if (hasLeft && hasRight && Equals(x, y))
                {
                    continue;
                }
            }
            catch (Exception ex) when (details is not null && !ExceptionHelper.IsCriticalFailure(ex))
            {
                partial = true;
                break;
            }
            if (message is not null)
            {
                return message;
            }
            if (++differenceCount > MaxDisplayedDifferences)
            {
                continue;
            }
            details ??= new StringBuilder();
            if (!hasLeft)
            {
                details.AppendLine($"  [{index}]: MISSING (actual has extra item: {FormatItem(y)})");
            }
            else if (!hasRight)
            {
                details.AppendLine($"  [{index}]: {FormatItem(x)} (missing in actual)");
            }
            else
            {
                details.AppendLine($"  [{index}]: Expected {FormatItem(x)}, Actual {FormatItem(y)}");
            }
        }

        if (details is null)
        {
            return null;
        }
        var sb = new StringBuilder();
        sb.AppendLine("Collection assertion failed:");
        int? totalExpected = partial ? KnownCount(expected) : expectedCount;
        int? totalActual = partial ? KnownCount(actual) : actualCount;
        if (totalExpected.HasValue && totalActual.HasValue)
        {
            sb.AppendLine($"Expected count: {totalExpected}");
            sb.AppendLine($"Actual count:   {totalActual}");
        }
        if (partial && (totalExpected != expectedCount || totalActual != actualCount))
        {
            sb.AppendLine("Comparison stopped early. Only the observed differences are shown.");
        }
        sb.AppendLine();
        sb.AppendLine("Differences:");
        sb.Append(details);
        if (differenceCount > MaxDisplayedDifferences)
        {
            sb.AppendLine($"  ... and {differenceCount - MaxDisplayedDifferences} more differences");
        }
        if (totalExpected == expectedItems.Count && totalActual == actualItems.Count)
        {
            sb.AppendLine();
            sb.AppendLine("Expected: [" + string.Join(", ", expectedItems.Select(FormatItem)) + "]");
            sb.AppendLine("Actual:   [" + string.Join(", ", actualItems.Select(FormatItem)) + "]");
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Formats a complex object comparison failure with JSON-like output.
    /// </summary>
    public static string FormatObjectDifference<T>(T? expected, T? actual)
    {
        if (expected == null && actual == null)
        {
            return "Both objects are null";
        }

        if (expected == null)
        {
            return $"Expected: <null>; Actual: {FormatObject(actual)}";
        }

        if (actual == null)
        {
            return $"Expected: {FormatObject(expected)}; Actual: <null>";
        }

        var sb = new StringBuilder();
        sb.AppendLine("Object assertion failed:");
        sb.AppendLine($"Expected type: {expected.GetType().Name}");
        sb.AppendLine($"Actual type:   {actual.GetType().Name}");
        sb.AppendLine();
        sb.AppendLine($"Expected: {FormatObject(expected)}");
        sb.AppendLine($"Actual:   {FormatObject(actual)}");

        return sb.ToString().TrimEnd();
    }

    private static int? KnownCount(IEnumerable items)
    {
        try
        {
            return (items as ICollection)?.Count;
        }
        catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
        {
            return null;
        }
    }

    private static int FindFirstDifference(string s1, string s2)
    {
        int minLength = Math.Min(s1.Length, s2.Length);
        for (int i = 0; i < minLength; i++)
        {
            if (s1[i] != s2[i])
            {
                return i;
            }
        }

        // If one string is a prefix of the other
        if (s1.Length != s2.Length)
        {
            return minLength;
        }

        return -1; // Strings are equal
    }

    private static void AppendStringWithHighlight(StringBuilder sb, string str, int start, int end, int highlightIndex)
    {
        int actualEnd = Math.Min(end, str.Length);

        if (start < str.Length)
        {
            // Before highlight
            if (highlightIndex > start && highlightIndex <= actualEnd)
            {
                sb.Append(EscapeString(str.Substring(start, highlightIndex - start)));

                // Highlight character
                if (highlightIndex < str.Length)
                {
                    sb.Append($"[{EscapeChar(str[highlightIndex])}]");

                    // After highlight
                    if (highlightIndex + 1 < actualEnd)
                    {
                        sb.Append(EscapeString(str.Substring(highlightIndex + 1, actualEnd - highlightIndex - 1)));
                    }
                }
                else
                {
                    sb.Append("[END]");
                }
            }
            else
            {
                sb.Append(EscapeString(str.Substring(start, actualEnd - start)));
            }
        }
        else if (highlightIndex == str.Length)
        {
            sb.Append("[END]");
        }
    }

    private static string EscapeString(string str)
    {
        return str
            .Replace("\r", "\\r")
            .Replace("\n", "\\n")
            .Replace("\t", "\\t")
            .Replace("\"", "\\\"");
    }

    private static string EscapeChar(char c)
    {
        return c switch
        {
            '\r' => "\\r",
            '\n' => "\\n",
            '\t' => "\\t",
            '\"' => "\\\"",
            _ => c.ToString()
        };
    }

    private static string FormatItem<T>(T? item)
    {
        if (item == null)
        {
            return "<null>";
        }

        if (item is string str)
        {
            return $"\"{EscapeString(str)}\"";
        }

        try
        {
            return item.ToString() ?? "<null>";
        }
        catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
        {
            return "<error>";
        }
    }

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075",
        Justification = "Reflection is reachable only when dynamic code is supported; Native AOT uses the non-reflective fallback.")]
    private static string FormatObject<T>(T? obj)
    {
        if (obj == null)
        {
            return "<null>";
        }

        var type = obj.GetType();

        // Handle common types with better formatting
        if (type.IsPrimitive || type == typeof(string) || type == typeof(decimal))
        {
            return obj.ToString() ?? "<null>";
        }

        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            return $"{type.Name} {{ {FormatItem(obj)} }}";
        }

        // For complex objects, show type and properties
        var sb = new StringBuilder();
        sb.Append(type.Name);
        sb.Append(" { ");

        var properties = type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        var propertyValues = new List<string>();

        foreach (var prop in properties.Take(MaxDisplayedProperties))
        {
            try
            {
                var value = prop.GetValue(obj);
                propertyValues.Add($"{prop.Name} = {FormatItem(value)}");
            }
            catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                propertyValues.Add($"{prop.Name} = <error>");
            }
        }

        sb.Append(string.Join(", ", propertyValues));

        if (properties.Length > MaxDisplayedProperties)
        {
            sb.Append($", ... ({properties.Length - MaxDisplayedProperties} more)");
        }

        sb.Append(" }");
        return sb.ToString();
    }
}
