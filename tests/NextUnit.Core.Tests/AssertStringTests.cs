namespace NextUnit.Core.Tests;

/// <summary>
/// Behavioral tests for ordinal string assertions.
/// </summary>
public class AssertStringTests
{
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
        // The string Contains overload uses ordinal comparison, so case differences fail.
        Assert.Throws<AssertionFailedException>(() => Assert.Contains("HELLO", "hello world"));
    }

    [Test]
    public void StringChecks_DistinguishNullFromEmptyAndLiteralMarkers()
    {
        string? missing = null;
        var prefix = Assert.Throws<AssertionFailedException>(() => Assert.StartsWith("item", missing));
        var suffix = Assert.Throws<AssertionFailedException>(() => Assert.EndsWith("item", missing));
        var absent = Assert.Throws<AssertionFailedException>(() => Assert.Contains("item", missing));
        var empty = Assert.Throws<AssertionFailedException>(() => Assert.Contains("item", string.Empty));
        var literal = Assert.Throws<AssertionFailedException>(() => Assert.Contains("item", "<null>"));
        Assert.EndsWith("Actual: <null>", prefix.Message);
        Assert.EndsWith("Actual: <null>", suffix.Message);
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
}
