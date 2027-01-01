using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using NextUnit.Internal;

namespace NextUnit;

public static partial class Assert
{
    /// <summary>
    /// Verifies that a string starts with a specified substring.
    /// </summary>
    /// <param name="expectedStart">The expected start of the string.</param>
    /// <param name="actual">The actual string.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the string does not start with the expected substring.</exception>
    public static void StartsWith(string expectedStart, string? actual, string? message = null) =>
        StartsWith(expectedStart, actual, StringComparison.Ordinal, message);

    /// <summary>
    /// Verifies that a string starts with a specified substring using the given comparison.
    /// </summary>
    /// <param name="expectedStart">The expected start of the string.</param>
    /// <param name="actual">The actual string.</param>
    /// <param name="comparison">The rules for the comparison.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the string does not start with the expected substring.</exception>
    public static void StartsWith(string expectedStart, string? actual, StringComparison comparison, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(expectedStart);

        if (actual is null || !actual.StartsWith(expectedStart, comparison))
        {
            throw new AssertionFailedException(message ?? AssertionMessageFormatter.FormatStringCheck(
                AssertionMessageFormatter.StringCheck.Prefix, expectedStart, actual, StringComparer.FromComparison(comparison)));
        }
    }

    /// <summary>
    /// Verifies that a string ends with a specified substring.
    /// </summary>
    /// <param name="expectedEnd">The expected end of the string.</param>
    /// <param name="actual">The actual string.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the string does not end with the expected substring.</exception>
    public static void EndsWith(string expectedEnd, string? actual, string? message = null) =>
        EndsWith(expectedEnd, actual, StringComparison.Ordinal, message);

    /// <summary>
    /// Verifies that a string ends with a specified substring using the given comparison.
    /// </summary>
    /// <param name="expectedEnd">The expected end of the string.</param>
    /// <param name="actual">The actual string.</param>
    /// <param name="comparison">The rules for the comparison.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the string does not end with the expected substring.</exception>
    public static void EndsWith(string expectedEnd, string? actual, StringComparison comparison, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(expectedEnd);

        if (actual is null || !actual.EndsWith(expectedEnd, comparison))
        {
            throw new AssertionFailedException(message ?? AssertionMessageFormatter.FormatStringCheck(
                AssertionMessageFormatter.StringCheck.Suffix, expectedEnd, actual, StringComparer.FromComparison(comparison)));
        }
    }

    /// <summary>
    /// Verifies that a string contains a specified substring.
    /// </summary>
    /// <param name="expectedSubstring">The substring expected to be in the string.</param>
    /// <param name="actual">The actual string.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the string does not contain the expected substring.</exception>
    public static void Contains(string expectedSubstring, string? actual, string? message = null) =>
        Contains(expectedSubstring, actual, StringComparison.Ordinal, message);

    /// <summary>
    /// Verifies that a string contains a specified substring using the given comparison.
    /// </summary>
    /// <param name="expectedSubstring">The substring expected to be in the string.</param>
    /// <param name="actual">The actual string.</param>
    /// <param name="comparison">The rules for the comparison.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the string does not contain the expected substring.</exception>
    public static void Contains(string expectedSubstring, string? actual, StringComparison comparison, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(expectedSubstring);

        if (actual is null || !actual.Contains(expectedSubstring, comparison))
        {
            throw new AssertionFailedException(message ?? AssertionMessageFormatter.FormatStringCheck(
                AssertionMessageFormatter.StringCheck.Substring, expectedSubstring, actual, StringComparer.FromComparison(comparison)));
        }
    }

    /// <summary>
    /// Verifies that a non-null string does not contain a substring using ordinal comparison.
    /// </summary>
    /// <param name="unexpectedSubstring">The substring that must be absent. An empty substring matches every string.</param>
    /// <param name="actual">The string to search.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="unexpectedSubstring"/> is null.</exception>
    /// <exception cref="AssertionFailedException">Thrown when the actual string is null or contains the substring.</exception>
    public static void DoesNotContainSubstring(string unexpectedSubstring, string? actual, string? message = null) =>
        DoesNotContainSubstring(unexpectedSubstring, actual, StringComparison.Ordinal, message);

    /// <summary>
    /// Verifies that a non-null string does not contain a substring using the given comparison.
    /// </summary>
    /// <param name="unexpectedSubstring">The substring that must be absent. An empty substring matches every string.</param>
    /// <param name="actual">The string to search.</param>
    /// <param name="comparison">The rules for the comparison.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="unexpectedSubstring"/> is null.</exception>
    /// <exception cref="AssertionFailedException">Thrown when the actual string is null or contains the substring.</exception>
    public static void DoesNotContainSubstring(string unexpectedSubstring, string? actual, StringComparison comparison, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(unexpectedSubstring);
        if (actual is null)
        {
            throw new AssertionFailedException(message ?? "Expected a non-null string.\nActual: <null>");
        }

        int index = actual.IndexOf(unexpectedSubstring, comparison);
        if (index >= 0)
        {
            throw new AssertionFailedException(
                message ?? $"String contains the unexpected substring at index {index} (UTF-16).");
        }
    }

    /// <summary>
    /// Verifies that a string matches a regular expression.
    /// </summary>
    /// <param name="expectedPattern">The regular expression pattern.</param>
    /// <param name="actual">The string to search.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the actual string is null or does not match.</exception>
    public static void Matches([StringSyntax(StringSyntaxAttribute.Regex)] string expectedPattern, [NotNull] string? actual, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(expectedPattern);

        RequireMatch(actual is not null && Regex.IsMatch(actual, expectedPattern), expectedPattern, actual, message);
    }

    /// <summary>
    /// Verifies that a string matches a regular expression.
    /// </summary>
    /// <param name="expectedRegex">The regular expression.</param>
    /// <param name="actual">The string to search.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the actual string is null or does not match.</exception>
    public static void Matches(Regex expectedRegex, [NotNull] string? actual, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(expectedRegex);

        RequireMatch(actual is not null && expectedRegex.IsMatch(actual), expectedRegex.ToString(), actual, message);
    }

    /// <summary>
    /// Verifies that a non-null string does not match a regular expression.
    /// </summary>
    /// <param name="unexpectedPattern">The regular expression pattern that must not match.</param>
    /// <param name="actual">The string to search.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the actual string is null or matches.</exception>
    public static void DoesNotMatch([StringSyntax(StringSyntaxAttribute.Regex)] string unexpectedPattern, [NotNull] string? actual, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(unexpectedPattern);

        RequireNoMatch(actual is null ? null : Regex.Match(actual, unexpectedPattern), actual, message);
    }

    /// <summary>
    /// Verifies that a non-null string does not match a regular expression.
    /// </summary>
    /// <param name="unexpectedRegex">The regular expression that must not match.</param>
    /// <param name="actual">The string to search.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the actual string is null or matches.</exception>
    public static void DoesNotMatch(Regex unexpectedRegex, [NotNull] string? actual, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(unexpectedRegex);

        RequireNoMatch(actual is null ? null : unexpectedRegex.Match(actual), actual, message);
    }

    private static void RequireMatch(bool matches, string pattern, [NotNull] string? actual, string? message)
    {
        if (!matches || actual is null)
        {
            throw new AssertionFailedException(message ?? AssertionMessageFormatter.FormatStringCheck(
                AssertionMessageFormatter.StringCheck.Pattern, pattern, actual));
        }
    }

    private static void RequireNoMatch(Match? match, [NotNull] string? actual, string? message)
    {
        if (actual is null)
        {
            throw new AssertionFailedException(message ?? "Expected a non-null string.\nActual: <null>");
        }

        if (match is { Success: true })
        {
            throw new AssertionFailedException(message ?? $"String matches the unexpected pattern at index {match.Index} (UTF-16).");
        }
    }
}
