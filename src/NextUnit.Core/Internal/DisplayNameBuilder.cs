using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace NextUnit.Internal;

/// <summary>
/// Provides unified display name building functionality for test cases.
/// Consolidates duplicate logic from ClassDataSourceExpander, CombinedDataSourceExpander, and TestDataExpander.
/// </summary>
internal static class DisplayNameBuilder
{
    private static readonly ConditionalWeakTable<Type, FormatterSlot> _formatterCache = new();
    private static readonly ConditionalWeakTable<Type, object> _warnedFormatters = new();
    private static readonly object _warningMarker = new();

    /// <summary>
    /// Builds a display name for a test case using the priority order:
    /// 1. Custom formatter (if formatterType is specified)
    /// 2. Custom template with placeholders (if customDisplayNameTemplate is specified)
    /// 3. Default formatting (MethodName(arg1, arg2, ...))
    /// </summary>
    /// <param name="methodName">The test method name.</param>
    /// <param name="customDisplayNameTemplate">Optional custom display name template with placeholders.</param>
    /// <param name="formatterType">Optional custom formatter type implementing IDisplayNameFormatter.</param>
    /// <param name="testClass">The test class type.</param>
    /// <param name="arguments">The test arguments.</param>
    /// <param name="argumentSetIndex">The index of the argument set (for default naming).</param>
    /// <returns>The formatted display name.</returns>
    public static string Build(
        string methodName,
        string? customDisplayNameTemplate,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type? formatterType,
        Type testClass,
        object?[] arguments,
        int argumentSetIndex)
    {
        // Priority 1: Custom formatter
        if (formatterType is not null)
        {
            try
            {
                var formatter = GetFormatter(formatterType);
                var context = new DisplayNameContext
                {
                    MethodName = methodName,
                    TestClass = testClass,
                    Arguments = arguments,
                    ArgumentSetIndex = argumentSetIndex
                };
                return formatter.Format(context) ?? throw new InvalidOperationException("Formatter returned null.");
            }
            catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
            {
                ReportFormatterFailure(formatterType, Diagnostics.Message(
                    ex is TargetInvocationException { InnerException: { } inner } ? inner : ex));
            }
        }

        // Priority 2: Custom template with placeholders
        if (customDisplayNameTemplate is not null)
        {
            return FormatWithPlaceholders(customDisplayNameTemplate, arguments);
        }

        // Priority 3: Default formatting
        if (arguments.Length == 0)
        {
            return methodName;
        }

        var formattedArgs = string.Join(", ", arguments.Select(FormatArgument));
        return $"{methodName}({formattedArgs})";
    }

    private static void ReportFormatterFailure(Type formatterType, string message)
    {
        // Warn once per formatter type: an always-failing formatter is invoked once per expanded data
        // row, so repeating the warning would flood logs and slow discovery on large data sources.
        if (!_warnedFormatters.TryAdd(formatterType, _warningMarker))
        {
            return;
        }

        // Route through a best-effort writer so the warning survives Release builds (Debug.WriteLine is
        // compiled out) without a closed/broken error stream turning discovery into a failure.
        Diagnostics.SafeWriteError($"[NextUnit] DisplayNameFormatter '{formatterType.FullName}' failed: {message}");
    }

    /// <summary>
    /// Formats a display name template by replacing placeholders with argument values.
    /// Supports {0}, {1}, etc. for positional arguments.
    /// Only placeholders in the original template are interpreted.
    /// </summary>
    /// <param name="template">The template string with placeholders.</param>
    /// <param name="arguments">The arguments to substitute.</param>
    /// <returns>The formatted display name.</returns>
    public static string FormatWithPlaceholders(string template, object?[] arguments)
    {
        StringBuilder? result = null;
        Dictionary<int, string>? formatted = null;
        var start = 0;
        for (var pos = 0; pos < template.Length; pos++)
        {
            if (template[pos] != '{')
            {
                continue;
            }
            var end = pos + 1;
            while (end < template.Length && char.IsAsciiDigit(template[end]))
            {
                end++;
            }
            var digits = template.AsSpan(pos + 1, end - pos - 1);
            if (end == template.Length || template[end] != '}' ||
                (digits.Length > 1 && digits[0] == '0') ||
                !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ||
                index >= arguments.Length)
            {
                continue;
            }

            result ??= new StringBuilder(template.Length);
            result.Append(template, start, pos - start);
            if (formatted is null || !formatted.TryGetValue(index, out var value))
            {
                value = FormatArgument(arguments[index]);
                if (template.AsSpan(end + 1).Contains('{'))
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

    /// <summary>
    /// Formats a single argument value for display.
    /// Handles null, strings, chars, booleans, enumerables, and general objects.
    /// </summary>
    /// <param name="arg">The argument to format.</param>
    /// <returns>The formatted string representation.</returns>
    public static string FormatArgument(object? arg) => FormatArgument(arg, null);

    private static string FormatArgument(object? arg, HashSet<object>? path)
    {
        try
        {
            return arg switch
            {
                null => "null",
                string s => $"\"{s}\"",
                char c => $"'{c}'",
                bool b => FormatBoolean(b),
                // A preview of a lazy argument can consume a one-shot stream before the test sees it.
                IEnumerable enumerable when IsPreviewable(enumerable) => FormatEnumerable(enumerable, path ?? new(ReferenceEqualityComparer.Instance)),
                IEnumerable => FormatSequenceType(arg.GetType()),
                // Data-source rows are formatted on whichever machine runs them, so anything culture
                // sensitive - a double, a decimal, a DateTime - would otherwise report a different name
                // per runner. The invariant culture keeps the reported name a property of the test.
                // The interface annotates ToString as non-null, but user implementations can
                // still return null; fall back to "null" like the general-object arm below.
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? "null",
                _ => arg.ToString() ?? "null"
            };
        }
        catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
        {
            return "<error>";
        }
    }

    /// <summary>
    /// Formats a boolean value as lowercase "true" or "false".
    /// </summary>
    /// <param name="value">The boolean value.</param>
    /// <returns>"true" or "false" in lowercase.</returns>
    public static string FormatBoolean(bool value) => value ? "true" : "false";

    /// <summary>
    /// Gets or creates a cached formatter instance for the specified type.
    /// </summary>
    /// <param name="formatterType">The formatter type.</param>
    /// <returns>The formatter instance.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the type cannot be instantiated or does not implement IDisplayNameFormatter.
    /// </exception>
    public static IDisplayNameFormatter GetFormatter(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type formatterType)
    {
        var slot = _formatterCache.GetOrAdd(formatterType, static _ => new FormatterSlot());
        return slot.GetOrCreate(formatterType);
    }

    // Creating the actual formatter in the table callback can run user constructors on losing threads.
    private sealed class FormatterSlot
    {
        private readonly Lock _gate = new();
        private IDisplayNameFormatter? _value;

        public IDisplayNameFormatter GetOrCreate(
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type type)
        {
            if (Volatile.Read(ref _value) is { } cached)
            {
                return cached;
            }
            lock (_gate)
            {
                if (_value is null)
                {
                    Volatile.Write(ref _value, CreateFormatter(type));
                }
                return _value;
            }
        }
    }

    private static IDisplayNameFormatter CreateFormatter(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type formatterType)
    {
        var instance = Activator.CreateInstance(formatterType)
            ?? throw new InvalidOperationException(
                $"Failed to create display name formatter of type '{formatterType.FullName}'. " +
                "Ensure the type has a public parameterless constructor.");

        var formatter = instance as IDisplayNameFormatter
            ?? throw new InvalidOperationException(
                $"Type '{formatterType.FullName}' must implement IDisplayNameFormatter " +
                "to be used as a display name formatter.");
        return formatter;
    }

    private static bool IsPreviewable(IEnumerable value)
    {
        var type = value.GetType();
        if (value is Array || type == typeof(ArrayList))
        {
            return true;
        }
        if (!type.IsGenericType)
        {
            return false;
        }

        // Collection interfaces alone do not guarantee that a custom implementation can be replayed.
        var definition = type.GetGenericTypeDefinition();
        return definition == typeof(List<>) || definition == typeof(HashSet<>) ||
            definition == typeof(Dictionary<,>) || definition == typeof(SortedDictionary<,>) ||
            definition == typeof(SortedList<,>) || definition == typeof(SortedSet<>) ||
            definition == typeof(Stack<>) || definition == typeof(Queue<>) || definition == typeof(LinkedList<>) ||
            definition == typeof(System.Collections.ObjectModel.ReadOnlyCollection<>) ||
            definition == typeof(System.Collections.Immutable.ImmutableArray<>) ||
            definition == typeof(System.Collections.Immutable.ImmutableList<>);
    }

    private static string FormatSequenceType(Type type)
    {
        var name = type.Name;
        if (name.StartsWith('<'))
        {
            return "IEnumerable";
        }
        var arity = name.IndexOf('`');
        return arity < 0 ? name : name[..arity];
    }

    private static string FormatEnumerable(IEnumerable enumerable, HashSet<object> path)
    {
        if (path.Count >= 12 || !path.Add(enumerable))
        {
            return "...";
        }
        try
        {
            var items = enumerable.Cast<object?>().Take(4).ToList();

            // Use at most three items from the already materialized list
            var displayCount = Math.Min(3, items.Count);
            var formatted = string.Join(", ", items.GetRange(0, displayCount).Select(item => FormatArgument(item, path)));

            if (items.Count > 3)
            {
                formatted += ", ...";
            }

            return $"[{formatted}]";
        }
        finally
        {
            path.Remove(enumerable);
        }
    }
}
