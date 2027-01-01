using System.Buffers;
using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace NextUnit.Internal;

internal static class AssertionMessageFormatter
{
    private const int ContextBefore = 20;
    private const int ContextAfter = 40;
    private const int MaxDisplayedDifferences = 10;
    private const int MaxDisplayedProperties = 5;
    private const int MaxDisplayedCollectionItems = 10;
    private const int MaxShortStringLength = 100;
    private const int MaxComparedNesting = 32;
    private const int MaxDisplayedNesting = 2;
    private const int BytesBefore = 8;
    private const int BytesAfter = 16;

    public static string FormatStringDifference(string? expected, string? actual)
    {
        if (expected is null || actual is null)
        {
            return $"Expected: {FormatItem(expected)}; Actual: {FormatItem(actual)}";
        }

        int index = FindFirstDifference(expected, actual);
        if (index < 0)
        {
            return $"Strings are equal: {FormatItem(expected)}";
        }

        if (DiagnosticPolicy.Structural)
        {
            return $"String assertion failed. Expected length {expected.Length}, actual length {actual.Length}. First difference at index {index} (UTF-16).";
        }

        bool full = expected.Length <= MaxShortStringLength && actual.Length <= MaxShortStringLength;
        var sb = new StringBuilder();
        sb.AppendLine("String assertion failed:");
        sb.AppendLine($"Expected length: {expected.Length}");
        sb.AppendLine($"Actual length:   {actual.Length}");
        sb.AppendLine($"First difference at index {index} (UTF-16):");
        AppendStringWithHighlight(sb.Append("Expected: "), expected, index, full);
        sb.AppendLine();
        AppendStringWithHighlight(sb.Append("Actual:   "), actual, index, full);
        return sb.ToString();
    }

    public static string? CompareCollections(IEnumerable expected, IEnumerable actual, string? message)
    {
        if (expected is Array expectedArray && actual is Array actualArray && !HaveSameShape(expectedArray, actualArray))
        {
            return message ?? new StringBuilder()
                .AppendLine("Collection assertion failed:")
                .AppendLine($"Expected shape: {FormatShape(expectedArray)}")
                .Append($"Actual shape:   {FormatShape(actualArray)}")
                .ToString();
        }
        if (expected is IList left && actual is IList right && PrimitivePrefixLength(left, right) is int prefix)
        {
            if (prefix == left.Count && prefix == right.Count)
            {
                return null;
            }
            if (message is not null)
            {
                return message;
            }
            if (IsExact<byte>(left.GetType()) && !DiagnosticPolicy.Structural)
            {
                return FormatByteDifference(Items<byte>(left), Items<byte>(right), prefix);
            }
            if (prefix >= MaxDisplayedCollectionItems)
            {
                return CompareFrom(expected, actual, null, prefix);
            }
        }
        return CompareFrom(expected, actual, message, 0);
    }

    private static string FormatByteDifference(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual, int index)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Collection assertion failed:");
        sb.AppendLine($"Expected count: {expected.Length}");
        sb.AppendLine($"Actual count:   {actual.Length}");
        sb.AppendLine();
        sb.AppendLine($"First difference at index {index} (0x{index:X}), bytes in hex:");
        AppendBytes(sb.Append("Expected: "), expected, index);
        sb.AppendLine();
        AppendBytes(sb.Append("Actual:   "), actual, index);
        return sb.ToString();
    }

    private static void AppendBytes(StringBuilder sb, ReadOnlySpan<byte> bytes, int index)
    {
        int start = Math.Max(0, index - BytesBefore);
        int end = index + Math.Min(bytes.Length - index, BytesAfter);
        if (start > 0)
        {
            sb.Append("... ");
        }
        for (int i = start; i < index; i++)
        {
            sb.Append($"{bytes[i]:X2} ");
        }
        sb.Append(index == bytes.Length ? "[END]" : $"[{bytes[index]:X2}]");
        for (int i = index + 1; i < end; i++)
        {
            sb.Append($" {bytes[i]:X2}");
        }
        if (end < bytes.Length)
        {
            sb.Append(" ...");
        }
    }

    private sealed record ItemDifference(
        string Path, object? Expected, object? Actual, bool HasExpected = true, bool HasActual = true);

    private static ItemDifference? CompareUnequalItems(object? expected, object? actual, int depth = 1)
    {
        if (depth > MaxComparedNesting || expected is not IList left || actual is not IList right || !HaveSameShape(left, right))
        {
            return new ItemDifference(string.Empty, expected, actual);
        }

        int? prefix = PrimitivePrefixLength(left, right);
        if (prefix == left.Count && prefix == right.Count)
        {
            return null;
        }
        using var expectedItems = EnumerateFrom(left, prefix ?? 0);
        using var actualItems = EnumerateFrom(right, prefix ?? 0);
        for (int index = prefix ?? 0; ; index++)
        {
            bool hasExpected = expectedItems.MoveNext();
            bool hasActual = actualItems.MoveNext();
            if (!hasExpected && !hasActual)
            {
                return null;
            }
            var x = hasExpected ? expectedItems.Current : null;
            var y = hasActual ? actualItems.Current : null;
            if (hasExpected && hasActual && Equals(x, y))
            {
                continue;
            }
            var difference = hasExpected && hasActual
                ? CompareUnequalItems(x, y, depth + 1)
                : new ItemDifference(string.Empty, x, y, hasExpected, hasActual);
            if (difference is not null)
            {
                return difference with { Path = $"{FormatPosition(left, right, index)}{difference.Path}" };
            }
        }
    }

    private static bool HaveSameShape(IList left, IList right)
    {
        if (left is not Array { Rank: > 1 } && right is not Array { Rank: > 1 })
        {
            return true;
        }
        return left is Array x && right is Array y && Lengths(x).SequenceEqual(Lengths(y));
    }

    private static IEnumerable<int> Lengths(Array array) => Enumerable.Range(0, array.Rank).Select(array.GetLength);

    private static string FormatShape(Array array) =>
        $"{array.GetType().GetElementType()!.Name}[{string.Join(", ", Lengths(array))}]";

    private static string FormatPosition(IEnumerable expected, IEnumerable actual, int index)
    {
        if (expected is not Array { Rank: > 1 } grid || actual is not Array)
        {
            return $"[{index}]";
        }

        var position = new int[grid.Rank];
        for (int dimension = grid.Rank - 1; dimension >= 0; dimension--)
        {
            (index, int offset) = Math.DivRem(index, grid.GetLength(dimension));
            position[dimension] = grid.GetLowerBound(dimension) + offset;
        }
        return $"[{string.Join(", ", position)}]";
    }

    private static int? PrimitivePrefixLength(IList left, IList right)
    {
        // Exact built-in types only: custom enumeration and CLR signed/unsigned array casts can disagree
        // with object.Equals.
        return left.GetType() switch
        {
            var type when IsExact<int>(type) => Prefix<int>(left, right),
            var type when IsExact<byte>(type) => Prefix<byte>(left, right),
            var type when IsExact<long>(type) => Prefix<long>(left, right),
            var type when IsExact<short>(type) => Prefix<short>(left, right),
            var type when IsExact<char>(type) => Prefix<char>(left, right),
            var type when IsExact<bool>(type) => Prefix<bool>(left, right),
            var type when IsExact<float>(type) => Prefix<float>(left, right),
            var type when IsExact<double>(type) => Prefix<double>(left, right),
            var type when IsExact<uint>(type) => Prefix<uint>(left, right),
            var type when IsExact<ulong>(type) => Prefix<ulong>(left, right),
            var type when IsExact<ushort>(type) => Prefix<ushort>(left, right),
            var type when IsExact<sbyte>(type) => Prefix<sbyte>(left, right),
            _ => null
        };

        static int? Prefix<T>(IList a, IList b) where T : IEquatable<T> =>
            IsExact<T>(b.GetType()) ? Items<T>(a).CommonPrefixLength(Items<T>(b)) : null;
    }

    private static bool IsExact<T>(Type type) => type == typeof(T[]) || type == typeof(List<T>);

    private static ReadOnlySpan<T> Items<T>(IList items) =>
        items is T[] array ? array : CollectionsMarshal.AsSpan((List<T>)items);

    private static IEnumerator<object?> EnumerateFrom(IEnumerable sequence, int start) =>
        start == 0 ? sequence.Cast<object?>().GetEnumerator() : Tail((IList)sequence, start);

    private static IEnumerator<object?> Tail(IList items, int start)
    {
        for (int index = start; index < items.Count; index++)
        {
            yield return items[index];
        }
    }

    // A second pass could consume a one-shot sequence again or read an array that a user's formatter changed.
    [InlineArray(MaxDisplayedCollectionItems)]
    private struct CollectionPreview
    {
        private object? _first;

        public void AppendTo(StringBuilder sb, int count)
        {
            sb.Append('[');
            for (int i = 0; i < count; i++)
            {
                if (i != 0)
                {
                    sb.Append(", ");
                }
                sb.Append(FormatElement(this[i]));
            }
            sb.AppendLine("]");
        }
    }

    private static string? CompareFrom(IEnumerable expected, IEnumerable actual, string? message, int start)
    {
        var leftArray = expected as object?[];
        var rightArray = actual as object?[];
        bool indexed = leftArray is not null && rightArray is not null;
        using var left = indexed ? null : EnumerateFrom(expected, start);
        using var right = indexed ? null : EnumerateFrom(actual, start);
        var expectedCount = start;
        var actualCount = start;
        var differenceCount = 0;
        bool capture = start == 0 && message is null && !DiagnosticPolicy.Structural &&
            expected is not Array { LongLength: > MaxDisplayedCollectionItems } &&
            actual is not Array { LongLength: > MaxDisplayedCollectionItems };
        var expectedItems = new CollectionPreview();
        var actualItems = new CollectionPreview();
        StringBuilder? details = null;
        // A lazy sequence may throw or never end after the mismatch.
        var scanArrays = expected is Array && actual is Array;
        var partial = false;
        var hasLeft = true;
        var hasRight = true;
        for (var index = start; ; index++)
        {
            if (details is not null && (!scanArrays || index >= 1024))
            {
                partial = true;
                break;
            }
            object? x, y;
            if (indexed)
            {
                hasLeft = index < leftArray!.Length;
                hasRight = index < rightArray!.Length;
                x = hasLeft ? leftArray[index] : null;
                y = hasRight ? rightArray[index] : null;
            }
            else
            {
                hasLeft = hasLeft && left!.MoveNext();
                hasRight = hasRight && right!.MoveNext();
                x = hasLeft ? left!.Current : null;
                y = hasRight ? right!.Current : null;
            }
            if (!hasLeft && !hasRight)
            {
                break;
            }
            if (hasLeft)
            {
                expectedCount++;
            }
            if (hasRight)
            {
                actualCount++;
            }
            if (capture)
            {
                if (index == MaxDisplayedCollectionItems)
                {
                    capture = false;
                }
                else
                {
                    expectedItems[index] = x;
                    actualItems[index] = y;
                }
            }

            ItemDifference? difference;
            try
            {
                if (hasLeft && hasRight && Equals(x, y))
                {
                    continue;
                }
                difference = hasLeft && hasRight
                    ? CompareUnequalItems(x, y)
                    : new ItemDifference(string.Empty, x, y, hasLeft, hasRight);
                if (difference is null)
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
            if (DiagnosticPolicy.Structural)
            {
                string reason = !difference.HasExpected ? "unexpected item" :
                    !difference.HasActual ? "missing item" : "different items";
                string path = $"{FormatPosition(expected, actual, index)}{difference.Path}";
                return $"Collection assertion failed at index {(path == $"[{index}]" ? $"{index}" : path)} ({reason}).";
            }
            if (++differenceCount > MaxDisplayedDifferences)
            {
                continue;
            }
            details ??= new StringBuilder();
            details.AppendLine($"  {FormatPosition(expected, actual, index)}{difference.Path}: {Describe(difference)}");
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
        if (capture && totalExpected == expectedCount && totalActual == actualCount)
        {
            sb.AppendLine();
            expectedItems.AppendTo(sb.Append("Expected: "), expectedCount);
            actualItems.AppendTo(sb.Append("Actual:   "), actualCount);
        }
        return sb.ToString().TrimEnd();
    }

    private static string Describe(ItemDifference difference)
    {
        var (_, x, y, hasExpected, hasActual) = difference;
        if (!hasExpected)
        {
            return $"MISSING (actual has extra item: {FormatElement(y)})";
        }
        string expected = FormatElement(x);
        if (!hasActual)
        {
            return $"{expected} (missing in actual)";
        }
        string actual = FormatElement(y);
        if (expected == actual && x is not null && y is not null && x.GetType() != y.GetType())
        {
            expected += $" ({x.GetType().Name})";
            actual += $" ({y.GetType().Name})";
        }
        return $"Expected {expected}, Actual {actual}{OrdinalDifferenceHint(x, y)}";
    }

    public static string FormatObjectDifference<T>(T? expected, T? actual)
    {
        if (DiagnosticPolicy.Structural)
        {
            return $"Object assertion failed. Expected {Shape(expected)}, actual {Shape(actual)}.";
        }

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
        int prefix = s1.AsSpan().CommonPrefixLength(s2.AsSpan());
        return prefix == s1.Length && prefix == s2.Length ? -1 : prefix;
    }

    private static void AppendStringWithHighlight(StringBuilder sb, string text, int index, bool full)
    {
        int focus = index > 0 && char.IsSurrogatePair(text, index - 1) ? index - 1 : index;
        int start = full ? 0 : Math.Max(0, focus - ContextBefore);
        int end = full ? text.Length : focus + Math.Min(text.Length - focus, ContextAfter);
        if (start > 0 && char.IsSurrogatePair(text, start - 1))
        {
            start--;
        }

        if (start > 0)
        {
            sb.Append("...");
        }
        AppendEscaped(sb, text, start, focus);
        if (focus == text.Length)
        {
            sb.Append("[END]");
            return;
        }

        sb.Append('[');
        int next = AppendEscaped(sb, text, focus, focus + 1);
        sb.Append(']');
        int written = AppendEscaped(sb, text, next, end);
        if (written < text.Length)
        {
            sb.Append("...");
        }

        if (Rune.TryGetRuneAt(text, focus, out var rune))
        {
            sb.Append($" (U+{rune.Value:X4})");
        }
        else
        {
            sb.Append($" (unpaired surrogate 0x{(int)text[focus]:X4})");
        }
    }

    private static int AppendEscaped(StringBuilder sb, string text, int start, int end)
    {
        var slice = text.AsSpan(start, end - start);
        if (CanAppendDirectly(slice))
        {
            sb.Append(slice);
            return end;
        }

        Span<char> buffer = stackalloc char[10];
        int index = start;
        while (index < end)
        {
            int written = WriteCharacter(text, ref index, buffer);
            sb.Append(buffer[..written]);
        }
        return index;
    }

    private static int WriteCharacter(string text, ref int index, Span<char> destination)
    {
        char c = text[index++];
        if (IsPlainAscii(c))
        {
            destination[0] = c;
            return 1;
        }

        string? escape = c switch
        {
            '\\' => @"\\",
            '"' => "\\\"",
            '\0' => @"\0",
            '\r' => @"\r",
            '\n' => @"\n",
            '\t' => @"\t",
            _ => null
        };
        if (escape is not null)
        {
            escape.CopyTo(destination);
            return escape.Length;
        }

        int value = c;
        if (Rune.TryGetRuneAt(text, index - 1, out var rune))
        {
            index += rune.Utf16SequenceLength - 1;
            if (!NeedsUnicodeEscape(rune))
            {
                return rune.EncodeToUtf16(destination);
            }
            value = rune.Value;
        }

        const string hex = "0123456789ABCDEF";
        int length = value > char.MaxValue ? 10 : 6;
        destination[0] = '\\';
        destination[1] = length == 10 ? 'U' : 'u';
        for (int offset = length - 1; offset >= 2; offset--)
        {
            destination[offset] = hex[value & 15];
            value >>= 4;
        }
        return length;
    }

    private static bool NeedsUnicodeEscape(Rune rune)
    {
        // Blank fillers and variation selectors hide differences although they are neither controls nor whitespace.
        if (rune.IsAscii)
        {
            return Rune.IsControl(rune);
        }

        return Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
            or UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
            || rune.Value is 0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or 0x2800 or 0x3164 or 0xFFA0
                or 0xFFFE or 0xFFFF or >= 0x180B and <= 0x180F or >= 0xFE00 and <= 0xFE0F
                or >= 0xE0100 and <= 0xE01EF;
    }

    internal enum StringCheck
    {
        Prefix,
        Suffix,
        Substring,
        Pattern
    }

    internal static string FormatStringCheck(
        StringCheck check, string expected, string? actual, StringComparer? comparer = null)
    {
        if (DiagnosticPolicy.Structural)
        {
            return check switch
            {
                StringCheck.Prefix => actual is null ? "Prefix check failed on a null string." : "Expected prefix was missing.",
                StringCheck.Suffix => actual is null ? "Suffix check failed on a null string." : "Expected suffix was missing.",
                StringCheck.Substring => actual is null ? "Substring check failed on a null string." : "Expected substring was missing.",
                StringCheck.Pattern => actual is null ? "Pattern check failed on a null string." : "Expected pattern did not match.",
                _ => throw new ArgumentOutOfRangeException(nameof(check))
            };
        }

        string heading = check switch
        {
            StringCheck.Prefix => "String does not start with expected value.\nExpected start: ",
            StringCheck.Suffix => "String does not end with expected value.\nExpected end: ",
            StringCheck.Substring => "String does not contain expected substring.\nExpected substring: ",
            StringCheck.Pattern => "String does not match expected pattern.\nExpected pattern: ",
            _ => throw new ArgumentOutOfRangeException(nameof(check))
        };

        if (expected.Length <= MaxShortStringLength && (actual is null || actual.Length <= MaxShortStringLength))
        {
            if (!CanAppendDirectly(expected) || (actual is not null && !CanAppendDirectly(actual)))
            {
                return FormatEscapedCheck(heading, expected, actual);
            }

            return actual is null
                ? $"{heading}\"{expected}\"\nActual: <null>"
                : FormatPrintableCheck(heading, expected, actual);
        }

        var sb = new StringBuilder(heading.Length + 24 +
            Math.Min(expected.Length, MaxShortStringLength) + Math.Min(actual?.Length ?? 0, MaxShortStringLength));
        sb.Append(heading);
        AppendQuoted(sb, expected);
        sb.Append("\nActual: ");
        if (actual is null)
        {
            return sb.Append("<null>").ToString();
        }
        AppendQuoted(sb, actual);
        string hint = check switch
        {
            StringCheck.Suffix when comparer is null || ReferenceEquals(comparer, StringComparer.Ordinal) =>
                SuffixDifferenceHint(expected, actual),
            StringCheck.Suffix or StringCheck.Pattern => string.Empty,
            StringCheck.Substring when expected.Length != actual.Length => string.Empty,
            _ => OrdinalDifferenceHint(expected, actual, comparer)
        };
        return sb.Append(hint).ToString();
    }

    private static string FormatPrintableCheck(string heading, string expected, string actual)
    {
        const string separator = "\"\nActual: \"";
        int length = heading.Length + expected.Length + actual.Length + separator.Length + 2;
        return string.Create(length, (heading, expected, actual), static (span, state) =>
        {
            state.heading.CopyTo(span);
            span = span[state.heading.Length..];
            span[0] = '"';
            state.expected.CopyTo(span[1..]);
            span = span[(1 + state.expected.Length)..];
            separator.CopyTo(span);
            state.actual.CopyTo(span[separator.Length..]);
            span[^1] = '"';
        });
    }

    private static string FormatEscapedCheck(string heading, string expected, string? actual)
    {
        Span<char> left = stackalloc char[QuotedCapacity(expected)];
        var quotedExpected = QuoteShort(expected, left);
        if (actual is null)
        {
            return string.Concat(heading, quotedExpected, "\nActual: <null>");
        }

        Span<char> right = stackalloc char[QuotedCapacity(actual)];
        return string.Concat(heading, quotedExpected, "\nActual: ", QuoteShort(actual, right));
    }

    private static int QuotedCapacity(string text) => text.Length * 6 + 2;

    private static ReadOnlySpan<char> QuoteShort(string text, Span<char> destination)
    {
        int written = 0;
        destination[written++] = '"';
        int index = 0;
        while (index < text.Length)
        {
            written += WriteCharacter(text, ref index, destination[written..]);
        }
        destination[written++] = '"';
        return destination[..written];
    }

    internal static string OrdinalDifferenceHint(object? expected, object? actual, object? comparer = null)
    {
        if (expected is not string left || actual is not string right ||
            (left.Length <= MaxShortStringLength && right.Length <= MaxShortStringLength))
        {
            return string.Empty;
        }

        bool ignoreCase = ReferenceEquals(comparer, StringComparer.OrdinalIgnoreCase);
        int index = ignoreCase ? FindOrdinalIgnoreCaseDifference(left, right) : FindFirstDifference(left, right);
        if (index < 0)
        {
            return string.Empty;
        }

        string qualifier = comparer is not null && !ignoreCase && !ReferenceEquals(comparer, StringComparer.Ordinal)
            && !ReferenceEquals(comparer, EqualityComparer<string>.Default)
            ? ", which the custom comparer may ignore. The deciding difference may be omitted" : string.Empty;
        string difference = index == right.Length ? "actual ended" :
            index == left.Length ? "expected ended" :
            ignoreCase ? "first case-insensitive ordinal difference" : "first ordinal difference";
        return $" [{difference} at index {index} (UTF-16){qualifier}]";
    }

    private static int FindOrdinalIgnoreCaseDifference(string left, string right)
    {
        int index = 0;
        while (index < left.Length && index < right.Length)
        {
            // Comparing UTF-16 units one by one would reject case pairs outside the BMP.
            int width = char.IsSurrogatePair(left, index) && char.IsSurrogatePair(right, index) ? 2 : 1;
            if (!left.AsSpan(index, width).Equals(right.AsSpan(index, width), StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
            index += width;
        }
        return left.Length == right.Length ? -1 : index;
    }

    private static string SuffixDifferenceHint(string expected, string? actual)
    {
        if (actual is null || (expected.Length <= MaxShortStringLength && actual.Length <= MaxShortStringLength))
        {
            return string.Empty;
        }

        int matched = 0;
        while (matched < expected.Length && matched < actual.Length && expected[^(matched + 1)] == actual[^(matched + 1)])
        {
            matched++;
        }
        return matched == actual.Length
            ? " [actual is shorter than the expected suffix]"
            : $" [suffix differs at actual index {actual.Length - matched - 1} (UTF-16)]";
    }

    private static bool IsPlainAscii(char c) => c is >= ' ' and <= '~' and not ('"' or '\\');

    private static bool CanAppendDirectly(ReadOnlySpan<char> text)
    {
        if (text.Length >= 8 && !text.ContainsAnyExceptInRange(' ', '~'))
        {
            return !text.ContainsAny('"', '\\');
        }

        // Keep malformed UTF-16 for the escape path instead of silently replacing it.
        while (!text.IsEmpty)
        {
            if (char.IsAscii(text[0]))
            {
                if (!IsPlainAscii(text[0]))
                {
                    return false;
                }
                text = text[1..];
                continue;
            }

            if (Rune.DecodeFromUtf16(text, out var rune, out int consumed) != OperationStatus.Done ||
                NeedsUnicodeEscape(rune))
            {
                return false;
            }
            text = text[consumed..];
        }
        return true;
    }

    internal static string QuoteString(string? text, string prefix = "")
    {
        if (text is null)
        {
            return prefix + "<null>";
        }

        if (DiagnosticPolicy.Structural)
        {
            return prefix + Shape(text);
        }

        if (text.Length <= MaxShortStringLength)
        {
            if (CanAppendDirectly(text))
            {
                return $"{prefix}\"{text}\"";
            }

            Span<char> buffer = stackalloc char[QuotedCapacity(text)];
            return string.Concat(prefix, QuoteShort(text, buffer));
        }

        var sb = new StringBuilder(prefix.Length + MaxShortStringLength + 2);
        sb.Append(prefix);
        AppendQuoted(sb, text);
        return sb.ToString();
    }

    private static void AppendQuoted(StringBuilder sb, string text)
    {
        sb.Append('"');
        if (text.Length <= MaxShortStringLength)
        {
            AppendEscaped(sb, text, 0, text.Length);
        }
        else
        {
            int end = MaxShortStringLength / 2;
            int start = text.Length - end;
            if (char.IsSurrogatePair(text, end - 1))
            {
                end--;
            }
            if (char.IsSurrogatePair(text, start - 1))
            {
                start++;
            }

            AppendEscaped(sb, text, 0, end);
            int omitted = start - end;
            string unit = omitted == 1 ? "unit" : "units";
            sb.Append($"\" ... ({omitted} UTF-16 code {unit} omitted) ... \"");
            AppendEscaped(sb, text, start, text.Length);
        }
        sb.Append('"');
    }

    internal static string OutsideTolerance<T>(T expected, T actual, T tolerance, T difference) =>
        DiagnosticPolicy.Structural ? "Values differ beyond the requested tolerance."
            : $"Expected: {expected} (±{tolerance}); Actual: {actual}; Difference: {difference}";

    internal static string WithinTolerance<T>(T notExpected, T actual, T tolerance) =>
        DiagnosticPolicy.Structural ? "Values are within the requested tolerance."
            : $"Did not expect: {actual} (within ±{tolerance} of {notExpected})";

    private static string Shape<T>(T? value) => value switch
    {
        null => "<null>",
        string text => $"<string length {text.Length}>",
        _ => $"<{value.GetType().Name}>"
    };

    private static string FormatItem<T>(T? item) => RenderValue(item, interpolate: false);

    private static string FormatElement(object? item, int depth = 0) =>
        item is byte value && !DiagnosticPolicy.Structural ? $"0x{value:X2}" : RenderValue(item, interpolate: false, depth);

    internal static string RenderValue<T>(T? item, bool interpolate, int depth = 0)
    {
        if (DiagnosticPolicy.Structural)
        {
            return Shape(item);
        }

        if (item == null)
        {
            return "<null>";
        }

        if (item is string str)
        {
            return QuoteString(str);
        }

        try
        {
            string text = (interpolate ? $"{item}" : item.ToString()) ?? "<null>";
            return item is IList list && depth < MaxDisplayedNesting && text == item.GetType().ToString()
                ? RenderList(list, depth)
                : text;
        }
        catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
        {
            return "<error>";
        }
    }

    private static string RenderList(IList list, int depth)
    {
        if (list is Array { Rank: > 1 } grid)
        {
            return FormatShape(grid);
        }

        var items = Enumerable.Range(0, Math.Min(list.Count, MaxDisplayedCollectionItems))
            .Select(index => FormatElement(list[index], depth + 1));
        string more = list.Count > MaxDisplayedCollectionItems ? $", ... ({list.Count - MaxDisplayedCollectionItems} more)" : string.Empty;
        return $"[{string.Join(", ", items)}{more}]";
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

        if (obj is string text)
        {
            return QuoteString(text);
        }
        if (type.IsPrimitive || type == typeof(decimal))
        {
            return obj.ToString() ?? "<null>";
        }

        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            return $"{type.Name} {{ {FormatItem(obj)} }}";
        }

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
