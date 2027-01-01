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

    /// <summary>
    /// Verifies that the runtime type of a value is not exactly <typeparamref name="T"/>. A null value passes.
    /// </summary>
    /// <typeparam name="T">The unexpected type.</typeparam>
    /// <param name="actual">The value to check.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the value has exactly this type.</exception>
    public static void IsNotType<T>(object? actual, string? message = null)
    {
        if (actual?.GetType() == typeof(T))
        {
            throw new AssertionFailedException(message ?? $"Did not expect type: {typeof(T)}");
        }
    }

    /// <summary>
    /// Verifies that a value cannot be assigned to <typeparamref name="T"/>. A null value passes.
    /// </summary>
    /// <typeparam name="T">The unexpected type, base type or interface.</typeparam>
    /// <param name="actual">The value to check.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the value is assignable.</exception>
    public static void IsNotAssignableFrom<T>(object? actual, string? message = null)
    {
        if (actual is T)
        {
            throw new AssertionFailedException(
                message ?? $"Did not expect a value assignable to: {typeof(T)}\nActual type: {actual.GetType()}");
        }
    }

    private static string DescribeTypeMismatch(string heading, Type expected, object? actual) =>
        $"{heading}: {expected}\nActual type: {actual?.GetType().ToString() ?? "<null>"}";
}
