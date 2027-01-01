using System.Text.RegularExpressions;

namespace NextUnit.Core.Tests;

public class AssertStringTests
{
    [Test]
    public void StringChecks_LimitBothValuesAndKeepTheEnds()
    {
        string longText = "start" + new string('a', 49_995) + "middle" + new string('z', 49_997) + "end";
        var errors = new[]
        {
            Assert.Throws<AssertionFailedException>(() => Assert.StartsWith(longText, "different")),
            Assert.Throws<AssertionFailedException>(() => Assert.EndsWith("different", longText)),
            Assert.Throws<AssertionFailedException>(() => Assert.Contains("different", longText)),
            Assert.Throws<AssertionFailedException>(() => Assert.Contains(longText, "different")),
            Assert.Throws<AssertionFailedException>(() => Assert.NotEqual(longText, longText)),
            Assert.Throws<AssertionFailedException>(() => Assert.Equal<string?>(longText, null)),
            Assert.Throws<AssertionFailedException>(() => Assert.Equal(new[] { longText }, new[] { "different" })),
            Assert.Throws<AssertionFailedException>(() => Assert.Equal<object>(longText, new object()))
        };

        foreach (var error in errors)
        {
            Assert.True(error.Message.Length < 1_000);
            Assert.Contains("\"start", error.Message);
            Assert.Contains("end\"", error.Message);
            Assert.Contains("99906 UTF-16 code units omitted", error.Message);
            Assert.DoesNotContainSubstring("middle", error.Message);
        }
    }

    [Test]
    public void StringChecks_KeepUnicodeScalarsIntactAtBothCutPoints()
    {
        string longText = new string('a', 49) + "\U0001F69Ahidden\U0001F69A" + new string('b', 49);
        var message = Assert.Throws<AssertionFailedException>(() => Assert.Contains("xyz", longText)).Message;
        Assert.Contains("10 UTF-16 code units omitted", message);
        Assert.DoesNotContainSubstring("hidden", message);
        Assert.DoesNotContainSubstring(@"\uD", message);
        Assert.False(message.Any(char.IsSurrogate));

        var firstOmission = Assert.Throws<AssertionFailedException>(() => Assert.Contains("abc", new string('x', 101)));
        Assert.Contains("1 UTF-16 code unit omitted", firstOmission.Message);
        string limit = new string('x', 98) + "\U0001F69A";
        Assert.EndsWith($"Actual: \"{limit}\"",
            Assert.Throws<AssertionFailedException>(() => Assert.EndsWith("different", limit)).Message);
    }

    [Test]
    public void StringChecks_BoundEscapedPreviewsAndPreserveCustomMessages()
    {
        var text = new string('\u001B', 50_000) + new string('\u202E', 50_000);
        var message = Assert.Throws<AssertionFailedException>(() => Assert.NotEqual(text, text)).Message;
        Assert.True(message.Length < 700);
        Assert.Contains(@"\u001B", message);
        Assert.Contains(@"\u202E", message);
        Assert.DoesNotContainSubstring("\u001B", message);
        Assert.DoesNotContainSubstring("\u202E", message);
        var custom = new string('x', 200) + "\ncustom";
        Assert.Equal(custom, Assert.Throws<AssertionFailedException>(() => Assert.Contains("abc", text, custom)).Message);
    }

    [Test]
    public void StringChecks_DistinguishLongValuesWithMatchingPreviews()
    {
        var prefix = new string('a', 100);
        var suffix = new string('z', 100);
        var left = prefix + "first" + suffix;
        var right = prefix + "other" + suffix;
        var errors = new[]
        {
            Assert.Throws<AssertionFailedException>(() => Assert.StartsWith(left, right)),
            Assert.Throws<AssertionFailedException>(() => Assert.Equal(new[] { left }, new[] { right })),
            Assert.Throws<AssertionFailedException>(() => Assert.Equal(left, right, StringComparer.Ordinal))
        };
        foreach (var error in errors)
        {
            Assert.Contains("ordinal difference at index 100 (UTF-16)", error.Message);
            Assert.DoesNotContainSubstring("other", error.Message);
        }
    }

    [Test]
    public void StringChecks_LocateDifferencesInUnequalLengthPreviews()
    {
        var run = new string('x', 60);
        var expected = run + "A" + run;
        var changed = run + "B" + run;
        var longer = changed + "more";
        Assert.Contains("ordinal difference at index 60 (UTF-16)",
            Assert.Throws<AssertionFailedException>(() => Assert.StartsWith(expected, longer)).Message);
        Assert.Contains("actual index 64 (UTF-16)",
            Assert.Throws<AssertionFailedException>(() => Assert.EndsWith(expected, "more" + changed)).Message);
        Assert.Contains("actual ended at index 60",
            Assert.Throws<AssertionFailedException>(() => Assert.StartsWith(expected, run)).Message);
        Assert.Contains("actual is shorter",
            Assert.Throws<AssertionFailedException>(() => Assert.EndsWith(expected, run)).Message);
        Assert.Contains("ordinal difference at index 60 (UTF-16)",
            Assert.Throws<AssertionFailedException>(() => Assert.Equal(new[] { expected }, new[] { longer })).Message);
        Assert.DoesNotContainSubstring("ordinal difference",
            Assert.Throws<AssertionFailedException>(() => Assert.Contains(expected, longer)).Message);
    }

    [Test]
    public void StringChecks_IdentifyCustomComparisonAndQuoteStringValuesOnce()
    {
        var run = new string('x', 120);
        var left = "A" + run + "1" + run;
        var right = "a" + run + "2" + run;
        var error = Assert.Throws<AssertionFailedException>(() => Assert.Equal(left, right, StringComparer.OrdinalIgnoreCase));
        Assert.Contains("case-insensitive ordinal difference at index 121 (UTF-16)", error.Message);
        var supplementary = Assert.Throws<AssertionFailedException>(() =>
            Assert.Equal("\U00010400" + run + "1", "\U00010428" + run + "2", StringComparer.OrdinalIgnoreCase));
        Assert.Contains("difference at index 122 (UTF-16)", supplementary.Message);
        var custom = Assert.Throws<AssertionFailedException>(() => Assert.Equal(left, right, StringComparer.InvariantCultureIgnoreCase));
        Assert.Contains("custom comparer may ignore", custom.Message);
        Assert.Equal("Did not expect: \"\"", Assert.Throws<AssertionFailedException>(() => Assert.NotEqual("", "")).Message);
        Assert.Equal("Subset contains element \"a\\nb\" not found in superset.",
            Assert.Throws<AssertionFailedException>(() => Assert.Subset(new[] { "a\nb" }, Array.Empty<string>())).Message);
    }

    [Test]
    public void StringChecks_FormatWholeFieldsAtTheShortStringLimit()
    {
        string expected = new string('x', 98) + "\U0001F69A";
        string actual = new string('y', 98) + "\U0001F600";
        var plain = Assert.Throws<AssertionFailedException>(() => Assert.StartsWith(expected, actual));
        Assert.Equal($"String does not start with expected value.\nExpected start: \"{expected}\"\nActual: \"{actual}\"", plain.Message);

        const string needle = "\"\t\\\r\n\0";
        const string text = "a\uD800b\uDC00\U000E0100";
        var mixed = Assert.Throws<AssertionFailedException>(() => Assert.Contains(needle, text));
        Assert.Equal("String does not contain expected substring.\nExpected substring: \"\\\"\\t\\\\\\r\\n\\0\"\nActual: \"a\\uD800b\\uDC00\\U000E0100\"", mixed.Message);
        var absent = Assert.Throws<AssertionFailedException>(() => Assert.EndsWith(needle, null));
        Assert.Equal("String does not end with expected value.\nExpected end: \"\\\"\\t\\\\\\r\\n\\0\"\nActual: <null>", absent.Message);
    }

    [Test]
    public void StringChecks_BoundAllocationsWhenEveryCodeUnitNeedsEscaping()
    {
        string expected = new('\u202E', 100);
        string actual = new('\u001B', 100);
        string escapedExpected = string.Concat(Enumerable.Repeat(@"\u202E", 100));
        string escapedActual = string.Concat(Enumerable.Repeat(@"\u001B", 100));
        Action fail = () => Assert.EndsWith(expected, actual);
        var error = Assert.Throws<AssertionFailedException>(fail);
        Assert.Equal($"String does not end with expected value.\nExpected end: \"{escapedExpected}\"\nActual: \"{escapedActual}\"", error.Message);
        Assert.Equal($"Did not expect: \"{escapedActual}\"",
            Assert.Throws<AssertionFailedException>(() => Assert.NotEqual(actual, actual)).Message);

        const int runs = 8;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < runs; i++)
        {
            Assert.Throws<AssertionFailedException>(fail);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.True(allocated < 2L * runs * error.Message.Length * sizeof(char), $"Allocated {allocated} bytes.");
    }

    [Test]
    public void StringChecks_ShortMessagesKeepTheirExactFieldsAndNamedEscapes()
    {
        var prefix = Assert.Throws<AssertionFailedException>(() => Assert.StartsWith("abc", "abd"));
        var contains = Assert.Throws<AssertionFailedException>(() => Assert.Contains("abc", "abd"));
        Assert.Equal("String does not start with expected value.\nExpected start: \"abc\"\nActual: \"abd\"", prefix.Message);
        Assert.Equal("String does not contain expected substring.\nExpected substring: \"abc\"\nActual: \"abd\"", contains.Message);
        var controls = Assert.Throws<AssertionFailedException>(() => Assert.EndsWith("x", "\0\r\n\t"));
        Assert.EndsWith("Actual: \"\\0\\r\\n\\t\"", controls.Message);
    }

    [Test]
    public void StringChecks_KeepPrintableScalarsAndEscapeInvalidOrHiddenOnes()
    {
        const string visible = "注文\U0001F69A";
        var printable = Assert.Throws<AssertionFailedException>(() => Assert.EndsWith("café", visible));
        Assert.EndsWith($"Expected end: \"café\"\nActual: \"{visible}\"", printable.Message);

        const string malformed = "a\uD800b\uDC00\U000E0100";
        var escaped = Assert.Throws<AssertionFailedException>(() => Assert.Contains("xyz", malformed));
        Assert.EndsWith("Actual: \"a\\uD800b\\uDC00\\U000E0100\"", escaped.Message);
    }

    [Test]
    public void StringChecks_DirectQuotingMatchesTheEscapeRulesAtAsciiBoundaries()
    {
        const string plain = " !0AZaz~";
        var message = Assert.Throws<AssertionFailedException>(() => Assert.Contains("missing", plain)).Message;
        Assert.Equal("String does not contain expected substring.\nExpected substring: \"missing\"\nActual: \" !0AZaz~\"", message);
        Assert.Equal("Did not expect: \" !0AZaz~\"", Assert.Throws<AssertionFailedException>(() => Assert.NotEqual(plain, plain)).Message);

        const string escaped = "\u001F \"\\~\u007F\u0080\u200B";
        const string quoted = "\"\\u001F \\\"\\\\~\\u007F\\u0080\\u200B\"";
        var prefix = Assert.Throws<AssertionFailedException>(() => Assert.StartsWith(escaped, plain)).Message;
        var suffix = Assert.Throws<AssertionFailedException>(() => Assert.EndsWith(plain, escaped)).Message;
        Assert.Contains($"Expected start: {quoted}\nActual: \"{plain}\"", prefix);
        Assert.EndsWith($"Actual: {quoted}", suffix);
        Assert.Equal($"Did not expect: {quoted}", Assert.Throws<AssertionFailedException>(() => Assert.NotEqual(escaped, escaped)).Message);
    }

    [Test]
    public void StartsWith_MatchingPrefix_DoesNotThrow()
    {
        Assert.StartsWith("Hello", "Hello world");
    }

    [Test]
    public void StartsWith_NonMatchingPrefix_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.StartsWith("Bye", "Hello world"));
        Assert.Contains("does not start with", ex.Message);
    }

    [Test]
    public void StartsWith_NullActual_Throws()
    {
        Assert.Throws<AssertionFailedException>(() => Assert.StartsWith("Hello", null));
    }

    [Test]
    public void StartsWith_NullExpected_ThrowsArgumentNull()
    {
        Assert.Throws<ArgumentNullException>(() => Assert.StartsWith(null!, "value"));
    }

    [Test]
    public void EndsWith_MatchingSuffix_DoesNotThrow()
    {
        Assert.EndsWith("world", "Hello world");
    }

    [Test]
    public void EndsWith_NonMatchingSuffix_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.EndsWith("planet", "Hello world"));
        Assert.Contains("does not end with", ex.Message);
    }

    [Test]
    public void EndsWith_NullActual_Throws()
    {
        Assert.Throws<AssertionFailedException>(() => Assert.EndsWith("world", null));
    }

    [Test]
    public void Contains_SubstringPresent_DoesNotThrow()
    {
        Assert.Contains("lo wo", "Hello world");
    }

    [Test]
    public void Contains_SubstringAbsent_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.Contains("xyz", "Hello world"));
        Assert.Contains("does not contain expected substring", ex.Message);
    }

    [Test]
    public void Contains_NullActual_Throws()
    {
        Assert.Throws<AssertionFailedException>(() => Assert.Contains("lo", (string?)null));
    }

    [Test]
    public void Contains_CaseSensitive_Throws()
    {
        Assert.Throws<AssertionFailedException>(() => Assert.Contains("HELLO", "hello world"));
    }

    [Test]
    public void StringChecks_DistinguishNullFromEmptyAndLiteralMarkers()
    {
        string? missing = null;
        var prefix = Assert.Throws<AssertionFailedException>(() => Assert.StartsWith("注文", missing));
        var suffix = Assert.Throws<AssertionFailedException>(() => Assert.EndsWith("item\n", missing));
        var clipped = Assert.Throws<AssertionFailedException>(() => Assert.Contains(new string('x', 101), missing));
        var absent = Assert.Throws<AssertionFailedException>(() => Assert.Contains("item", missing));
        var empty = Assert.Throws<AssertionFailedException>(() => Assert.Contains("item", string.Empty));
        var literal = Assert.Throws<AssertionFailedException>(() => Assert.Contains("item", "<null>"));
        Assert.Equal("String does not start with expected value.\nExpected start: \"注文\"\nActual: <null>", prefix.Message);
        Assert.EndsWith("Expected end: \"item\\n\"\nActual: <null>", suffix.Message);
        Assert.Contains("1 UTF-16 code unit omitted", clipped.Message);
        Assert.EndsWith("Actual: <null>", clipped.Message);
        Assert.EndsWith("Actual: <null>", absent.Message);
        Assert.EndsWith("Actual: \"\"", empty.Message);
        Assert.EndsWith("Actual: \"<null>\"", literal.Message);
    }

    [Test]
    public void StringChecks_EscapeInvisibleCharactersAndLiteralEscapes()
    {
        var prefix = Assert.Throws<AssertionFailedException>(() => Assert.StartsWith("\"a\t", "\"a\\t"));
        var suffix = Assert.Throws<AssertionFailedException>(() => Assert.EndsWith("ok\n", "ok\r\n"));
        var contains = Assert.Throws<AssertionFailedException>(() => Assert.Contains("in stock", "in\u00A0stock"));
        Assert.EndsWith("Expected start: \"\\\"a\\t\"\nActual: \"\\\"a\\\\t\"", prefix.Message);
        Assert.EndsWith("Expected end: \"ok\\n\"\nActual: \"ok\\r\\n\"", suffix.Message);
        Assert.EndsWith("Expected substring: \"in stock\"\nActual: \"in\\u00A0stock\"", contains.Message);
    }

    [Test]
    public void StringChecks_PreserveCustomMessages()
    {
        const string Custom = "first\nsecond";
        Assert.Equal(Custom, Assert.Throws<AssertionFailedException>(() => Assert.StartsWith("X", null, Custom)).Message);
        Assert.Equal(Custom, Assert.Throws<AssertionFailedException>(() => Assert.EndsWith("X", null, Custom)).Message);
        Assert.Equal(Custom, Assert.Throws<AssertionFailedException>(() => Assert.Contains("X", "", Custom)).Message);
    }

    [Test]
    public void DoesNotContainSubstring_UsesOrdinalComparison()
    {
        Assert.DoesNotContainSubstring("internal:", "INTERNAL: status");
        Assert.DoesNotContainSubstring("é", "e\u0301");
        Assert.DoesNotContainSubstring("x", string.Empty);
        Assert.DoesNotContain('x', "abc");
        Assert.DoesNotContain("ab", new[] { "abc" });
        Assert.DoesNotContain("abc", c => c == 'x');
    }

    [Test]
    public void DoesNotContainSubstring_ReportsFirstMatchWithoutPrintingEitherValue()
    {
        var ex = Assert.Throws<AssertionFailedException>(
            () => Assert.DoesNotContainSubstring("internal:", "\U0001F69Ainternal: draft internal:"));
        Assert.Equal("String contains the unexpected substring at index 2 (UTF-16).", ex.Message);
    }

    [Test]
    public void DoesNotContainSubstring_RejectsNullAndAnEmptyNeedle()
    {
        var invalid = Assert.Throws<ArgumentNullException>(() => Assert.DoesNotContainSubstring(null!, "text"));
        Assert.Equal("unexpectedSubstring", invalid.ParamName);
        var missing = Assert.Throws<AssertionFailedException>(() => Assert.DoesNotContainSubstring("item", null));
        Assert.Contains("Actual: <null>", missing.Message);
        var empty = Assert.Throws<AssertionFailedException>(() => Assert.DoesNotContainSubstring("", ""));
        Assert.Contains("index 0", empty.Message);
        Assert.Throws<AssertionFailedException>(() => Assert.DoesNotContainSubstring("", "text"));
    }

    [Test]
    public void DoesNotContainSubstring_PreservesCustomMessages()
    {
        var found = Assert.Throws<AssertionFailedException>(() => Assert.DoesNotContainSubstring("x", "xyz", "found"));
        var missing = Assert.Throws<AssertionFailedException>(() => Assert.DoesNotContainSubstring("x", null, "missing"));
        Assert.Equal("found", found.Message);
        Assert.Equal("missing", missing.Message);
    }

    [Test]
    public void Matches_ChecksARegularExpression()
    {
        Assert.Matches("^[0-9a-f]{4}$", "12ab");
        Assert.DoesNotMatch("^[0-9]+$", "12ab");

        Assert.Equal("String does not match expected pattern.\nExpected pattern: \"^a$\"\nActual: \"b\"",
            Assert.Throws<AssertionFailedException>(() => Assert.Matches("^a$", "b")).Message);
        Assert.Contains("Actual: <null>", Assert.Throws<AssertionFailedException>(() => Assert.Matches("a", null)).Message);
        Assert.Equal("String matches the unexpected pattern at index 1 (UTF-16).",
            Assert.Throws<AssertionFailedException>(() => Assert.DoesNotMatch("b", "abc")).Message);
        Assert.Throws<AssertionFailedException>(() => Assert.DoesNotMatch("b", null));
        Assert.Throws<ArgumentNullException>(() => Assert.Matches((string)null!, "a"));
        Assert.Equal("custom", Assert.Throws<AssertionFailedException>(() => Assert.Matches("a", "b", "custom")).Message);
    }

    [Test]
    public void StringChecks_UseTheGivenComparison()
    {
        const StringComparison IgnoreCase = StringComparison.OrdinalIgnoreCase;
        Assert.StartsWith("READY", "ready now", IgnoreCase);
        Assert.EndsWith("NOW", "ready now", IgnoreCase);
        Assert.Contains("Y N", "ready now", IgnoreCase);
        Assert.DoesNotContainSubstring("later", "ready now", IgnoreCase);

        Assert.Throws<AssertionFailedException>(() => Assert.StartsWith("READY", "ready now", StringComparison.Ordinal));
        Assert.Throws<AssertionFailedException>(() => Assert.EndsWith("ready", "ready now", IgnoreCase));
        Assert.Throws<AssertionFailedException>(() => Assert.Contains("later", "ready now", IgnoreCase));
        Assert.Equal("String contains the unexpected substring at index 6 (UTF-16).",
            Assert.Throws<AssertionFailedException>(() => Assert.DoesNotContainSubstring("NOW", "ready now", IgnoreCase)).Message);
        Assert.Equal("custom", Assert.Throws<AssertionFailedException>(
            () => Assert.Contains("later", "ready now", IgnoreCase, "custom")).Message);
    }

    [Test]
    public void StringCheckHints_IgnoreTheCaseLikeTheComparison()
    {
        var actual = new string('a', 150);

        var prefix = Assert.Throws<AssertionFailedException>(
            () => Assert.StartsWith(new string('A', 120) + "b", actual, StringComparison.OrdinalIgnoreCase));
        Assert.Contains("[first case-insensitive ordinal difference at index 120 (UTF-16)]", prefix.Message);

        var suffix = Assert.Throws<AssertionFailedException>(
            () => Assert.EndsWith("b" + new string('A', 120), actual, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContainSubstring("suffix differs", suffix.Message);
    }

    [Test]
    public void Matches_AcceptsARegexWithOptions()
    {
        var regex = new Regex("^ready$", RegexOptions.IgnoreCase);
        Assert.Matches(regex, "READY");
        Assert.DoesNotMatch(regex, "not ready");

        Assert.Equal("String does not match expected pattern.\nExpected pattern: \"^ready$\"\nActual: \"no\"",
            Assert.Throws<AssertionFailedException>(() => Assert.Matches(regex, "no")).Message);
        Assert.Throws<AssertionFailedException>(() => Assert.DoesNotMatch(regex, "Ready"));
        Assert.Throws<AssertionFailedException>(() => Assert.DoesNotMatch(regex, null));
    }
}
