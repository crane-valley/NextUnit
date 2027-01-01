using System.Globalization;
using System.Text;

namespace NextUnit.Shared;

internal static class TestPlanText
{
    public const string Version = "1";

    public const char Class = 'C';
    public const char Test = 'T';
    public const char Method = 'M';
    public const char Row = 'R';
    public const char Text = 'S';
    public const char TestData = 'D';
    public const char ClassData = 'K';
    public const char Combined = 'P';
    public const char Source = 'F';

    public const string NoInstance = "NoInstance";
    public const string Repeat = "Repeat";
    public const string NotInParallel = "NotInParallel";
    public const string ConstraintKey = "ConstraintKey";
    public const string ParallelGroup = "ParallelGroup";
    public const string ParallelLimit = "ParallelLimit";
    public const string DependsOn = "DependsOn";
    public const string DependsOnAnyOutcome = "DependsOnAnyOutcome";
    public const string Skipped = "Skipped";
    public const string SkipReason = "SkipReason";
    public const string SkipCondition = "SkipCondition";
    public const string Explicit = "Explicit";
    public const string ExplicitReason = "ExplicitReason";
    public const string KeyedRow = "KeyedRow";
    public const string Category = "Category";
    public const string Tag = "Tag";
    public const string TestOutput = "TestOutput";
    public const string TestContext = "TestContext";
    public const string TimeoutMs = "TimeoutMs";
    public const string RetryCount = "RetryCount";
    public const string RetryDelayMs = "RetryDelayMs";
    public const string RetryPolicy = "RetryPolicy";
    public const string Flaky = "Flaky";
    public const string FlakyReason = "FlakyReason";
    public const string Culture = "Culture";
    public const string UICulture = "UICulture";
    public const string DisplayName = "DisplayName";
    public const string DisplayNameFormatter = "DisplayNameFormatter";
    public const string Priority = "Priority";

    public const string MemberName = "MemberName";
    public const string OtherType = "OtherType";
    public const string Unbound = "Unbound";
    public const string Async = "Async";
    public const string Deferred = "Deferred";
    public const string RowReader = "RowReader";
    public const string Shared = "Shared";
    public const string SharedKey = "SharedKey";
    public const string Parameter = "Parameter";
    public const string ParameterName = "ParameterName";
    public const string Inline = "Inline";

    public static string Escape(string value)
    {
        StringBuilder? result = null;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                result?.Append(c).Append(value[i + 1]);
                i++;
            }
            // C# ends a line at U+2028 and U+2029 too, and UTF-8 cannot carry a lone surrogate.
            else if (c is '\\' or '\u2028' or '\u2029' || char.IsControl(c) || char.IsSurrogate(c))
            {
                result ??= new StringBuilder().Append(value, 0, i);
                result.Append('\\').Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            }
            else
            {
                result?.Append(c);
            }
        }

        return result?.ToString() ?? value;
    }

    public static string Unescape(string value)
    {
        var result = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\')
            {
                result.Append((char)int.Parse(value.Substring(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                i += 4;
            }
            else
            {
                result.Append(value[i]);
            }
        }

        return result.ToString();
    }
}
