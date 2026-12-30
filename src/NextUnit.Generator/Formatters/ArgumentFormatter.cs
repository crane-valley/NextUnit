using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NextUnit.Generator.Helpers;
using NextUnit.Generator.Models;

namespace NextUnit.Generator.Formatters;

internal static class ArgumentFormatter
{
    public static string FormatArgumentValue(ConstantValue argument, ParameterDescriptor? targetParameter)
    {
        if (argument.IsNull && targetParameter is { IsValueType: true })
        {
            return $"default({targetParameter.FullyQualifiedTypeName})";
        }

        return argument.CodeLiteral;
    }

    public static string FormatArgumentValue(TypedConstant argument, ITypeSymbol? targetType)
    {
        if (argument.IsNull)
        {
            if (targetType != null && targetType.IsValueType)
            {
                return $"default({targetType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})";
            }
            return "null";
        }

        return argument.Kind switch
        {
            TypedConstantKind.Primitive => FormatPrimitiveValue(argument.Value!, argument.Type!),
            // Without the parentheses, a negative value would emit "(Direction)-1", which C# parses as a subtraction.
            TypedConstantKind.Enum => $"({argument.Type!.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})({FormatInvariant(argument.Value!)})",
            TypedConstantKind.Type => $"typeof({((ITypeSymbol)argument.Value!).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})",
            TypedConstantKind.Array => FormatArrayValue(argument),
            _ => "null"
        };
    }

    public static string FormatPrimitiveValue(object value, ITypeSymbol type)
    {
        return value switch
        {
            string str => AttributeHelper.ToLiteral(str),
            char c => SymbolDisplay.FormatLiteral(c, true),
            byte b => $"(byte){FormatInvariant(b)}",
            sbyte sb => $"(sbyte)({FormatInvariant(sb)})",
            short s => $"(short)({FormatInvariant(s)})",
            ushort us => $"(ushort){FormatInvariant(us)}",
            uint ui => $"{FormatInvariant(ui)}U",
            bool b => b.ToString().ToLowerInvariant(),
            long l => $"{l.ToString(CultureInfo.InvariantCulture)}L",
            ulong ul => $"{ul.ToString(CultureInfo.InvariantCulture)}UL",
            float f when float.IsNaN(f) => "global::System.Single.NaN",
            float f when float.IsPositiveInfinity(f) => "global::System.Single.PositiveInfinity",
            float f when float.IsNegativeInfinity(f) => "global::System.Single.NegativeInfinity",
            // The generator can run on .NET Framework, where the default format rounds float.MaxValue out of range
            // and "R" has round-trip bugs.
            float f => $"{f.ToString("G9", CultureInfo.InvariantCulture)}f",
            double d when double.IsNaN(d) => "global::System.Double.NaN",
            double d when double.IsPositiveInfinity(d) => "global::System.Double.PositiveInfinity",
            double d when double.IsNegativeInfinity(d) => "global::System.Double.NegativeInfinity",
            double d => $"{d.ToString("G17", CultureInfo.InvariantCulture)}d",
            decimal m => $"{m.ToString(CultureInfo.InvariantCulture)}m",
            // sv-SE writes a negative sign that the C# compiler rejects.
            _ => FormatInvariant(value)
        };
    }

    private static string FormatInvariant(object value) =>
        value is IFormattable formattable
            ? formattable.ToString(null, CultureInfo.InvariantCulture)
            : value.ToString() ?? "null";

    public static string FormatArrayValue(TypedConstant argument)
    {
        var elementType = ((IArrayTypeSymbol)argument.Type!).ElementType;
        var elements = argument.Values;

        if (elements.IsEmpty)
        {
            return $"global::System.Array.Empty<{elementType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}>()";
        }

        var builder = new StringBuilder();
        builder.Append($"new {elementType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}[] {{ ");

        for (var i = 0; i < elements.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }
            builder.Append(FormatArgumentValue(elements[i], elementType));
        }

        builder.Append(" }");
        return builder.ToString();
    }

    public static string BuildArgumentsLiteral(EquatableArray<ConstantValue> arguments)
    {
        if (arguments.IsDefaultOrEmpty)
        {
            return "global::System.Array.Empty<object?>()";
        }

        var builder = new StringBuilder();
        builder.Append("new object?[] { ");

        for (var i = 0; i < arguments.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }

            builder.Append(arguments[i].CodeLiteral);
        }

        builder.Append(" }");
        return builder.ToString();
    }
}
