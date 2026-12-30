using Microsoft.CodeAnalysis.Diagnostics;
using NextUnit.Shared;

namespace NextUnit.Generator.Helpers;

internal static class GeneratorOptions
{
    public const string MaxTestCasesPerMethodKey = "build_property.NextUnitMaxTestCasesPerMethod";

    public static (bool GenerateIndex, bool CompactRepeats) ReadRegistryFlags(AnalyzerConfigOptions options)
        => (Enabled(options, "build_property.NextUnitGenerateTestIndex"), Enabled(options, "build_property.NextUnitCompactRepeats"));

    private static bool Enabled(AnalyzerConfigOptions options, string key)
        => options.TryGetValue(key, out var raw) && bool.TryParse(raw, out var value) && value;

    // A tuple, because the pipeline compares this value and netstandard2.0 has no IsExternalInit for a record.
    public static (int Cap, string? UnusableValue) ReadMaxTestCasesPerMethod(AnalyzerConfigOptions globalOptions)
    {
        _ = globalOptions.TryGetValue(MaxTestCasesPerMethodKey, out var raw);

        return TestCaseExpansionPolicy.TryResolve(raw, out var cap) ? (cap, null) : (cap, raw);
    }
}
