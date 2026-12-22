using System.Diagnostics;
using System.Text.RegularExpressions;

namespace BenchmarkSupport;

internal static class TestRunSummary
{
    private static readonly string[] _testArguments = ["--progress", "off", "--no-ansi"];
    public static string TestArguments => string.Join(' ', _testArguments);

    private static readonly Regex _summary = new(
        @"^Test run summary: Passed![^\r\n]*\r?\n\s*total: +(\d+)\r?\n\s*failed: +0\r?\n\s*succeeded: +(\d+)\r?\n\s*skipped: +(\d+)\r?$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static void Configure(ProcessStartInfo startInfo, bool isTest)
    {
        if (isTest)
        {
            foreach (var argument in _testArguments)
            {
                startInfo.ArgumentList.Add(argument);
            }
        }

        startInfo.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en-US";
        startInfo.Environment["TESTINGPLATFORM_UI_LANGUAGE"] = "en-us";
        startInfo.Environment["TESTINGPLATFORM_TELEMETRY_OPTOUT"] = "1";
        startInfo.Environment["TUNIT_DISABLE_HTML_REPORTER"] = "true";
        startInfo.Environment.Remove("REQUIRED_SERVICE_FOR_TEST");
        foreach (var key in startInfo.Environment.Keys.Where(key => key.StartsWith("NEXTUNIT_", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            startInfo.Environment.Remove(key);
        }
    }

    public static string Verify(string output, int total, int skipped = 0)
    {
        var start = output.LastIndexOf("Test run summary:", StringComparison.Ordinal);
        var match = start < 0 ? Match.Empty : _summary.Match(output, start);
        if (!match.Success || match.Index != start
            || match.Groups[1].Value != total.ToString(System.Globalization.CultureInfo.InvariantCulture)
            || match.Groups[2].Value != (total - skipped).ToString(System.Globalization.CultureInfo.InvariantCulture)
            || match.Groups[3].Value != skipped.ToString(System.Globalization.CultureInfo.InvariantCulture))
        {
            throw new InvalidOperationException($"Expected {total - skipped} passed and {skipped} skipped tests.{Environment.NewLine}{output}");
        }

        return match.Value;
    }
}
