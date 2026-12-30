using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using NextUnit.Generator.Models;
using NextUnit.Shared;

namespace NextUnit.Generator.Formatters;

internal static class DisplayNameFormatter
{
    public static string BuildMatrixDisplayName(
        string methodName,
        string? customDisplayName,
        EquatableArray<MatrixParameterDescriptor> matrixParameters,
        EquatableArray<ConstantValue> combination)
    {
        if (customDisplayName is not null)
        {
            return FormatDisplayNameWithPlaceholders(customDisplayName, combination);
        }

        var builder = new StringBuilder();
        builder.Append(methodName);
        builder.Append('(');

        for (var i = 0; i < combination.Length && i < matrixParameters.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }

            builder.Append(matrixParameters[i].ParameterName);
            builder.Append(": ");
            builder.Append(combination[i].DisplayLiteral);
        }

        builder.Append(')');
        return builder.ToString();
    }

    public static string BuildParameterizedDisplayName(string methodName, string? customDisplayName, EquatableArray<ConstantValue> arguments)
    {
        if (customDisplayName is not null)
        {
            return FormatDisplayNameWithPlaceholders(customDisplayName, arguments);
        }

        var argsBuilder = new StringBuilder();
        argsBuilder.Append(methodName);
        argsBuilder.Append('(');

        for (var i = 0; i < arguments.Length; i++)
        {
            if (i > 0)
            {
                argsBuilder.Append(", ");
            }

            argsBuilder.Append(arguments[i].DisplayLiteral);
        }

        argsBuilder.Append(')');
        return argsBuilder.ToString();
    }

    public static string FormatDisplayNameWithPlaceholders(string template, EquatableArray<ConstantValue> arguments) =>
        DisplayNameTemplate.Format(template, arguments, arguments.Length, static (args, index) => args[index].DisplayLiteral);

    public static string FormatArgumentForDisplay(TypedConstant argument)
    {
        if (argument.IsNull)
        {
            return "null";
        }

        return argument.Kind switch
        {
            TypedConstantKind.Primitive => FormatPrimitiveForDisplay(argument.Value!),
            TypedConstantKind.Enum => $"{argument.Type!.Name}.{FormatPrimitiveForDisplay(argument.Value!)}",
            TypedConstantKind.Type => $"typeof({((ITypeSymbol)argument.Value!).Name})",
            TypedConstantKind.Array => FormatArrayForDisplay(argument),
            _ => argument.Value is null ? "null" : FormatPrimitiveForDisplay(argument.Value)
        };
    }

    public static string FormatPrimitiveForDisplay(object value)
    {
        return value switch
        {
            string str => $"\"{str}\"",
            char c => $"'{c}'",
            bool b => b.ToString().ToLowerInvariant(),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "null"
        };
    }

    public static string FormatArrayForDisplay(TypedConstant argument)
    {
        var elements = argument.Values;

        if (elements.IsEmpty)
        {
            return "[]";
        }

        var builder = new StringBuilder();
        builder.Append('[');

        for (var i = 0; i < Math.Min(elements.Length, 3); i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }
            builder.Append(FormatArgumentForDisplay(elements[i]));
        }

        if (elements.Length > 3)
        {
            builder.Append(", ...");
        }

        builder.Append(']');
        return builder.ToString();
    }
}
