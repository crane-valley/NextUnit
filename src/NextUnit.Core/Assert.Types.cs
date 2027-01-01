using System.Diagnostics.CodeAnalysis;

namespace NextUnit;

public static partial class Assert
{
    /// <summary>
    /// Verifies that the runtime type of a value is exactly <typeparamref name="T"/>.
    /// Use <see cref="IsAssignableFrom{T}"/> to accept derived types.
    /// </summary>
    /// <typeparam name="T">The expected type.</typeparam>
    /// <param name="actual">The value to check.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <returns>The value as <typeparamref name="T"/>.</returns>
    /// <exception cref="AssertionFailedException">Thrown when the value is null or has a different type.</exception>
    public static T IsType<T>([NotNull] object? actual, string? message = null)
    {
        if (actual is null || actual.GetType() != typeof(T))
        {
            throw new AssertionFailedException(message ?? DescribeTypeMismatch("Expected type", typeof(T), actual));
        }

        return (T)actual;
    }

    /// <summary>
    /// Verifies that a value can be assigned to <typeparamref name="T"/>.
    /// Use <see cref="IsType{T}"/> to require an exact match.
    /// </summary>
    /// <typeparam name="T">The expected type, base type or interface.</typeparam>
    /// <param name="actual">The value to check.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <returns>The value as <typeparamref name="T"/>.</returns>
    /// <exception cref="AssertionFailedException">Thrown when the value is null or not assignable.</exception>
    public static T IsAssignableFrom<T>([NotNull] object? actual, string? message = null)
    {
        if (actual is not T value)
        {
            throw new AssertionFailedException(message ?? DescribeTypeMismatch("Expected a value assignable to", typeof(T), actual));
        }

        return value;
    }

    private static string DescribeTypeMismatch(string heading, Type expected, object? actual) =>
        $"{heading}: {expected}\nActual type: {actual?.GetType().ToString() ?? "<null>"}";
}
