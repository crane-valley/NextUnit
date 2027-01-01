using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace NextUnit;

public static partial class Assert
{
    private static readonly double[] _powersOfTen =
    [
        1.0,
        0.1,
        0.01,
        0.001,
        0.0001,
        0.00001,
        0.000001,
        0.0000001,
        0.00000001,
        0.000000001,
        0.0000000001,
        0.00000000001,
        0.000000000001,
        0.0000000000001,
        0.00000000000001,
        0.000000000000001
    ];

    private static readonly decimal[] _powersOfTenDecimal =
    [
        1.0m,
        0.1m,
        0.01m,
        0.001m,
        0.0001m,
        0.00001m,
        0.000001m,
        0.0000001m,
        0.00000001m,
        0.000000001m,
        0.0000000001m,
        0.00000000001m,
        0.000000000001m,
        0.0000000000001m,
        0.00000000000001m,
        0.000000000000001m,
        0.0000000000000001m,
        0.00000000000000001m,
        0.000000000000000001m,
        0.0000000000000000001m,
        0.00000000000000000001m,
        0.000000000000000000001m,
        0.0000000000000000000001m,
        0.00000000000000000000001m,
        0.000000000000000000000001m,
        0.0000000000000000000000001m,
        0.00000000000000000000000001m,
        0.000000000000000000000000001m,
        0.0000000000000000000000000001m
    ];

    /// <summary>
    /// Verifies that two values are equal.
    /// </summary>
    /// <remarks>
    /// Two sequences are equal when they have equal elements in the same order. Elements that are
    /// arrays or lists are compared the same way. Other elements use their own equality.
    /// Two arrays must also have the same number of dimensions and the same lengths.
    /// </remarks>
    /// <typeparam name="T">The type of values to compare.</typeparam>
    /// <param name="expected">The expected value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the values are not equal.</exception>
    public static void Equal<T>(T expected, T actual, string? message = null)
    {
        if (expected is string expectedStr && actual is string actualStr)
        {
            if (expectedStr != actualStr)
            {
                throw new AssertionFailedException(message ??
                    Internal.AssertionMessageFormatter.FormatStringDifference(expectedStr, actualStr));
            }
            return;
        }

        if (expected is IEnumerable expectedEnum && actual is IEnumerable actualEnum
            && expected is not string && actual is not string)
        {
            if (ReferenceEquals(expectedEnum, actualEnum))
            {
                return;
            }

            var difference = Internal.AssertionMessageFormatter.CompareCollections(expectedEnum, actualEnum, message);
            if (difference is not null)
            {
                throw new AssertionFailedException(difference);
            }
            return;
        }

        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            if (expected != null && actual != null &&
                !expected.GetType().IsPrimitive && !actual.GetType().IsPrimitive &&
                expected.GetType() != typeof(decimal) && actual.GetType() != typeof(decimal))
            {
                throw new AssertionFailedException(message ??
                    Internal.AssertionMessageFormatter.FormatObjectDifference(expected, actual));
            }

            throw new AssertionFailedException(
                message ?? $"Expected: {DescribeEqualityValue(expected)}; Actual: {DescribeEqualityValue(actual)}");
        }
    }

    /// <summary>
    /// Verifies that two sequences contain equal elements in the same order.
    /// The sequences can have different types, such as an array and the result of a query.
    /// </summary>
    /// <typeparam name="T">The type of elements in the sequences.</typeparam>
    /// <param name="expected">The expected sequence.</param>
    /// <param name="actual">The actual sequence.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the sequences are not equal.</exception>
    [OverloadResolutionPriority(-1)]
    public static void Equal<T>(IEnumerable<T>? expected, IEnumerable<T>? actual, string? message = null)
    {
        if (expected is string && actual is not (null or string))
        {
            expected = expected.ToArray();
        }
        else if (actual is string && expected is not (null or string))
        {
            actual = actual.ToArray();
        }

        Equal<IEnumerable<T>?>(expected, actual, message);
    }

    /// <summary>
    /// Verifies that two sequences contain equal elements in the same order, using a comparer for the elements.
    /// </summary>
    /// <typeparam name="T">The type of elements in the sequences.</typeparam>
    /// <param name="expected">The expected sequence.</param>
    /// <param name="actual">The actual sequence.</param>
    /// <param name="comparer">The comparer for the elements.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the sequences are not equal.</exception>
    [OverloadResolutionPriority(-1)]
    public static void Equal<T>(
        IEnumerable<T>? expected, IEnumerable<T>? actual, IEqualityComparer<T> comparer, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(comparer);

        if (ReferenceEquals(expected, actual))
        {
            return;
        }

        if (expected is null || actual is null)
        {
            throw new AssertionFailedException(message ?? (expected is null
                ? "Expected: <null>; Actual: a sequence"
                : "Expected: a sequence; Actual: <null>"));
        }

        using var left = expected.GetEnumerator();
        using var right = actual.GetEnumerator();
        for (var index = 0; ; index++)
        {
            var hasLeft = left.MoveNext();
            var hasRight = right.MoveNext();
            if (!hasLeft && !hasRight)
            {
                return;
            }

            if (!hasLeft || !hasRight || !comparer.Equals(left.Current, right.Current))
            {
                throw new AssertionFailedException(message ??
                    $"Sequences differ at index {index}.\n" +
                    $"Expected: {(hasLeft ? DescribeValue(left.Current) : "<end of sequence>")}\n" +
                    $"Actual: {(hasRight ? DescribeValue(right.Current) : "<end of sequence>")}");
            }
        }
    }

    /// <summary>
    /// Verifies that two date and time values are equal within a tolerance. The <see cref="DateTime.Kind"/> is ignored.
    /// </summary>
    /// <param name="expected">The expected value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="precision">The maximum allowed difference. Must be zero or positive.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the values differ by more than the tolerance.</exception>
    public static void Equal(DateTime expected, DateTime actual, TimeSpan precision, string? message = null) =>
        RequireWithin(expected, actual, (expected - actual).Duration(), precision, message);

    /// <summary>
    /// Verifies that two points in time are equal within a tolerance, whatever their offsets.
    /// </summary>
    /// <param name="expected">The expected value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="precision">The maximum allowed difference. Must be zero or positive.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the values differ by more than the tolerance.</exception>
    public static void Equal(DateTimeOffset expected, DateTimeOffset actual, TimeSpan precision, string? message = null) =>
        RequireWithin(expected, actual, (expected - actual).Duration(), precision, message);

    private static void RequireWithin<T>(T expected, T actual, TimeSpan difference, TimeSpan precision, string? message)
        where T : IFormattable
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(precision, TimeSpan.Zero);

        if (difference > precision)
        {
            throw new AssertionFailedException(message ?? Internal.AssertionMessageFormatter.OutsideTolerance(
                expected.ToString("O", CultureInfo.InvariantCulture),
                actual.ToString("O", CultureInfo.InvariantCulture),
                precision.ToString(),
                difference.ToString()));
        }
    }

    // Quoting tells the text "<null>" apart from the null marker.
    private static string DescribeEqualityValue<T>(T value) =>
        value is string { Length: 0 } && !Internal.DiagnosticPolicy.Structural ? string.Empty : DescribeValue(value);

    /// <summary>
    /// Verifies that two values are equal using a custom comparer.
    /// </summary>
    /// <typeparam name="T">The type of values to compare.</typeparam>
    /// <param name="expected">The expected value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="comparer">The comparer to use for equality comparison.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the values are not equal.</exception>
    public static void Equal<T>(T expected, T actual, IEqualityComparer<T> comparer, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(comparer);

        if (!comparer.Equals(expected, actual))
        {
            throw new AssertionFailedException(
                message ?? $"Expected: {DescribeEqualityValue(expected)}; Actual: {DescribeEqualityValue(actual)}" +
                    Internal.AssertionMessageFormatter.OrdinalDifferenceHint(expected, actual, comparer));
        }
    }

    /// <summary>
    /// Verifies that two double values are equal within a specified precision.
    /// </summary>
    /// <param name="expected">The expected value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="precision">The number of decimal places to compare.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the values are not equal within the specified precision.</exception>
    public static void Equal(double expected, double actual, int precision, string? message = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(precision);

        if (IsNonFinite(expected) || IsNonFinite(actual))
        {
            if (!expected.Equals(actual))
            {
                throw new AssertionFailedException(
                    message ?? $"Expected: {DescribeValue(expected)}; Actual: {DescribeValue(actual)}");
            }
            return;
        }

        var tolerance = ToleranceForPrecision(precision);

        if (!IsWithinTolerance(expected, actual, tolerance, out var difference))
        {
            throw new AssertionFailedException(
                message ?? Internal.AssertionMessageFormatter.OutsideTolerance(expected, actual, tolerance, difference));
        }
    }

    /// <summary>
    /// Verifies that two double values are equal within an absolute tolerance.
    /// </summary>
    /// <param name="expected">The expected value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="tolerance">The maximum allowed absolute difference. Must be zero or positive.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="tolerance"/> is negative or NaN.</exception>
    /// <exception cref="AssertionFailedException">Thrown when the values differ by more than the tolerance.</exception>
    /// <remarks>
    /// Following xUnit semantics, NaN is considered equal to NaN and each infinity is
    /// considered equal to itself, so those cases pass regardless of the tolerance.
    /// </remarks>
    public static void Equal(double expected, double actual, double tolerance, string? message = null)
    {
        ValidateTolerance(tolerance);

        if (!IsWithinTolerance(expected, actual, tolerance, out var difference))
        {
            throw new AssertionFailedException(
                message ?? Internal.AssertionMessageFormatter.OutsideTolerance(expected, actual, tolerance, difference));
        }
    }

    /// <summary>
    /// Verifies that two decimal values are equal within a specified precision.
    /// </summary>
    /// <param name="expected">The expected value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="precision">The number of decimal places to compare.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the values are not equal within the specified precision.</exception>
    public static void Equal(decimal expected, decimal actual, int precision, string? message = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(precision);

        var tolerance = DecimalToleranceForPrecision(precision);

        if (!IsWithinTolerance(expected, actual, tolerance, out var difference))
        {
            throw new AssertionFailedException(
                message ?? Internal.AssertionMessageFormatter.OutsideTolerance(expected, actual, tolerance, difference));
        }
    }

    /// <summary>
    /// Verifies inequality using the default comparer for <typeparamref name="T"/>.
    /// </summary>
    /// <remarks>
    /// Arrays and lists normally compare by reference here. To compare their elements in order,
    /// use <see cref="NotSequenceEqual{T}"/>. To test reference identity, use <see cref="NotSame"/>.
    /// </remarks>
    /// <typeparam name="T">The type of values to compare.</typeparam>
    /// <param name="notExpected">The value that should not match the actual value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the values are equal.</exception>
    public static void NotEqual<T>(T notExpected, T actual, string? message = null)
    {
        if (EqualityComparer<T>.Default.Equals(notExpected, actual))
        {
            const string prefix = "Did not expect: ";
            throw new AssertionFailedException(message ?? (actual is string text
                ? Internal.AssertionMessageFormatter.QuoteString(text, prefix)
                : prefix + DescribeValue(actual)));
        }
    }

    /// <summary>
    /// Verifies that two values are not equal using a custom comparer.
    /// </summary>
    /// <typeparam name="T">The type of values to compare.</typeparam>
    /// <param name="notExpected">The value that should not match the actual value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="comparer">The comparer to use for equality comparison.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the values are equal.</exception>
    [OverloadResolutionPriority(-1)]
    public static void NotEqual<T>(T notExpected, T actual, IEqualityComparer<T> comparer, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(comparer);

        if (comparer.Equals(notExpected, actual))
        {
            throw new AssertionFailedException(
                message ?? $"Did not expect: {DescribeValue(actual)} (equal to {DescribeValue(notExpected)} for the comparer)");
        }
    }

    /// <summary>
    /// Verifies that two sequences differ in length or in at least one corresponding element.
    /// </summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="notExpected">The sequence that should differ from the actual sequence.</param>
    /// <param name="actual">The actual sequence.</param>
    /// <param name="message">Optional failure message.</param>
    /// <remarks>
    /// Elements are compared in order with the default comparer for <typeparamref name="T"/>.
    /// Nested arrays and lists use their own equality, which normally compares references.
    /// Compare each inner sequence explicitly when its contents matter.
    /// Two nulls or two references to the same sequence are equal without enumeration.
    /// </remarks>
    /// <exception cref="AssertionFailedException">Thrown when the sequences are equal.</exception>
    public static void NotSequenceEqual<T>(IEnumerable<T>? notExpected, IEnumerable<T>? actual, string? message = null)
    {
        if (ReferenceEquals(notExpected, actual) ||
            (notExpected is not null && actual is not null && notExpected.SequenceEqual(actual)))
        {
            throw new AssertionFailedException(message ?? (actual is null
                ? "Expected different sequences, but both were null."
                : "Expected different sequences, but the elements were equal in the same order."));
        }
    }

    /// <summary>
    /// Verifies that two double values are not equal within a specified precision.
    /// </summary>
    /// <param name="notExpected">The value that should not match the actual value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="precision">The number of decimal places to compare.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the values are equal within the specified precision.</exception>
    public static void NotEqual(double notExpected, double actual, int precision, string? message = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(precision);

        if (IsNonFinite(notExpected) || IsNonFinite(actual))
        {
            if (notExpected.Equals(actual))
            {
                throw new AssertionFailedException(
                    message ?? $"Did not expect: {DescribeValue(actual)}");
            }
            return;
        }

        var tolerance = ToleranceForPrecision(precision);

        if (IsWithinTolerance(notExpected, actual, tolerance, out _))
        {
            throw new AssertionFailedException(
                message ?? Internal.AssertionMessageFormatter.WithinTolerance(notExpected, actual, tolerance));
        }
    }

    /// <summary>
    /// Verifies that two double values are not equal within an absolute tolerance.
    /// </summary>
    /// <param name="notExpected">The value that should not match the actual value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="tolerance">The maximum allowed absolute difference. Must be zero or positive.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="tolerance"/> is negative or NaN.</exception>
    /// <exception cref="AssertionFailedException">Thrown when the values differ by no more than the tolerance.</exception>
    /// <remarks>
    /// Following xUnit semantics, NaN is considered equal to NaN and each infinity is
    /// considered equal to itself, so those cases are treated as equal and therefore fail.
    /// </remarks>
    public static void NotEqual(double notExpected, double actual, double tolerance, string? message = null)
    {
        ValidateTolerance(tolerance);

        if (IsWithinTolerance(notExpected, actual, tolerance, out _))
        {
            throw new AssertionFailedException(
                message ?? Internal.AssertionMessageFormatter.WithinTolerance(notExpected, actual, tolerance));
        }
    }

    /// <summary>
    /// Verifies that two decimal values are not equal within a specified precision.
    /// </summary>
    /// <param name="notExpected">The value that should not match the actual value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="precision">The number of decimal places to compare.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the values are equal within the specified precision.</exception>
    public static void NotEqual(decimal notExpected, decimal actual, int precision, string? message = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(precision);

        var tolerance = DecimalToleranceForPrecision(precision);

        if (IsWithinTolerance(notExpected, actual, tolerance, out _))
        {
            throw new AssertionFailedException(
                message ?? Internal.AssertionMessageFormatter.WithinTolerance(notExpected, actual, tolerance));
        }
    }

    private static void ValidateTolerance(double tolerance)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tolerance);

        // double.NaN has its sign bit set, so ThrowIfNegative rejects it first. Only a NaN with a clear sign bit gets here.
        if (double.IsNaN(tolerance))
        {
            throw new ArgumentOutOfRangeException(nameof(tolerance), "Tolerance must be a number.");
        }
    }

    private static bool IsNonFinite(double value) => double.IsNaN(value) || double.IsInfinity(value);

    private static double ToleranceForPrecision(int precision) =>
        precision < _powersOfTen.Length
            ? _powersOfTen[precision]
            : Math.Pow(10, -precision);

    private static decimal DecimalToleranceForPrecision(int precision) =>
        precision < _powersOfTenDecimal.Length ? _powersOfTenDecimal[precision] : 0m;

    // Exact equality comes first, because the difference of two NaNs or two infinities is NaN.
    private static bool IsWithinTolerance(double expected, double actual, double tolerance, out double difference)
    {
        if (expected.Equals(actual))
        {
            difference = 0d;
            return true;
        }

        difference = Math.Abs(expected - actual);
        return difference <= tolerance;
    }

    private static bool IsWithinTolerance(decimal expected, decimal actual, decimal tolerance, out decimal difference)
    {
        difference = Math.Abs(expected - actual);
        return difference <= tolerance;
    }
}
