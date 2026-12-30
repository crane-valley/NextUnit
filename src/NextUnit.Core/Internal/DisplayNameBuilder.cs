using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using NextUnit.Shared;

namespace NextUnit.Internal;

internal static class DisplayNameBuilder
{
    private static readonly ConditionalWeakTable<Type, FormatterSlot> _formatterCache = new();
    private static readonly ConditionalWeakTable<Type, object> _warnedFormatters = new();
    private static readonly object _warningMarker = new();

    public static string Build(
        string methodName,
        string? customDisplayNameTemplate,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type? formatterType,
        Type testClass,
        object?[] arguments,
        int argumentSetIndex)
    {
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

        if (customDisplayNameTemplate is not null)
        {
            return FormatWithPlaceholders(customDisplayNameTemplate, arguments);
        }

        if (arguments.Length == 0)
        {
            return methodName;
        }

        if (arguments.Length == 1)
        {
            return $"{methodName}({FormatArgument(arguments[0])})";
        }

        var formattedArgs = string.Join(", ", arguments.Select(FormatArgument));
        return $"{methodName}({formattedArgs})";
    }

    private static void ReportFormatterFailure(Type formatterType, string message)
    {
        if (!_warnedFormatters.TryAdd(formatterType, _warningMarker))
        {
            return;
        }

        Diagnostics.SafeWriteError($"[NextUnit] DisplayNameFormatter '{formatterType.FullName}' failed: {message}");
    }

    public static string FormatWithPlaceholders(string template, object?[] arguments) =>
        DisplayNameTemplate.Format(template, arguments, arguments.Length, static (args, index) => FormatArgument(args[index]));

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
                // Previewing a lazy argument could consume a one-shot stream before the test sees it.
                IEnumerable enumerable when IsPreviewable(enumerable) => FormatEnumerable(enumerable, path ?? new(ReferenceEqualityComparer.Instance)),
                IEnumerable => FormatSequenceType(arg.GetType()),
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? "null",
                _ => arg.ToString() ?? "null"
            };
        }
        catch (Exception ex) when (!ExceptionHelper.IsCriticalFailure(ex))
        {
            return "<error>";
        }
    }

    public static string FormatBoolean(bool value) => value ? "true" : "false";

    public static IDisplayNameFormatter GetFormatter(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type formatterType)
    {
        var slot = _formatterCache.GetOrAdd(formatterType, static _ => new FormatterSlot());
        return slot.GetOrCreate(formatterType);
    }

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

            // Copied before formatting, because a user formatter can change its source.
            string Show(int index) => FormatArgument(items[index], path);
            return items.Count switch
            {
                0 => "[]",
                1 => $"[{Show(0)}]",
                2 => $"[{Show(0)}, {Show(1)}]",
                3 => $"[{Show(0)}, {Show(1)}, {Show(2)}]",
                _ => $"[{Show(0)}, {Show(1)}, {Show(2)}, ...]"
            };
        }
        finally
        {
            path.Remove(enumerable);
        }
    }
}
