using System.Globalization;
using NextUnit.Generator.Helpers;

namespace NextUnit.Generator.Formatters;

internal static class LiteralFormatter
{
    public static string Bool(bool value) => value ? "true" : "false";

    public static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);

    public static string NullableInt(int? value) => value is int number ? Int(number) : "null";

    public static string NullableString(string? value) =>
        value is not null ? AttributeHelper.ToLiteral(value) : "null";

    public static string NullableTypeof(string? typeName) =>
        typeName is not null ? $"typeof({typeName})" : "null";
}
