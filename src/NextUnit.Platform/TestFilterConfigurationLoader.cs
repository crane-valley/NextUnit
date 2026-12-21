using System.Text.RegularExpressions;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Services;

namespace NextUnit.Platform;

/// <summary>
/// Builds a <see cref="TestFilterConfiguration"/> from command-line options and environment
/// variables.
/// </summary>
/// <remarks>
/// Command-line options win over environment variables for every filter: the environment is the
/// ambient default a CI job sets once, and an explicit argument is the caller overriding it for a
/// single run.
/// </remarks>
internal static class TestFilterConfigurationLoader
{
    public static TestFilterConfiguration Load(IServiceProvider services)
    {
        var config = new TestFilterConfiguration();
        var commandLineOptions = services.GetService<ICommandLineOptions>();

        var includeCategories = GetFilterValues(
            commandLineOptions,
            NextUnitCommandLineOptionsProvider.CategoryOption,
            "NEXTUNIT_INCLUDE_CATEGORIES");
        if (includeCategories.Count > 0)
        {
            config.IncludeCategories = includeCategories;
        }

        var excludeCategories = GetFilterValues(
            commandLineOptions,
            NextUnitCommandLineOptionsProvider.ExcludeCategoryOption,
            "NEXTUNIT_EXCLUDE_CATEGORIES");
        if (excludeCategories.Count > 0)
        {
            config.ExcludeCategories = excludeCategories;
        }

        var includeTags = GetFilterValues(
            commandLineOptions,
            NextUnitCommandLineOptionsProvider.TagOption,
            "NEXTUNIT_INCLUDE_TAGS");
        if (includeTags.Count > 0)
        {
            config.IncludeTags = includeTags;
        }

        var excludeTags = GetFilterValues(
            commandLineOptions,
            NextUnitCommandLineOptionsProvider.ExcludeTagOption,
            "NEXTUNIT_EXCLUDE_TAGS");
        if (excludeTags.Count > 0)
        {
            config.ExcludeTags = excludeTags;
        }

        // Load test name patterns (wildcard support)
        var testNamePatterns = GetFilterValues(
            commandLineOptions,
            NextUnitCommandLineOptionsProvider.TestNameOption,
            "NEXTUNIT_TEST_NAME");
        if (testNamePatterns.Count > 0)
        {
            config.TestNamePatterns = testNamePatterns;
        }

        var testNameRegexPatterns = GetRegexPatterns(commandLineOptions);
        if (testNameRegexPatterns.Count > 0)
        {
            config.TestNameRegexPatterns = CompileRegexPatterns(testNameRegexPatterns);
        }

        config.IncludeExplicitTests = LoadIncludeExplicitTests(commandLineOptions);

        return config;
    }

    internal static IReadOnlyList<string> GetRegexPatterns(ICommandLineOptions? commandLineOptions) =>
        GetFilterValues(commandLineOptions, NextUnitCommandLineOptionsProvider.TestNameRegexOption, "NEXTUNIT_TEST_NAME_REGEX");

    internal static List<Regex> CompileRegexPatterns(IReadOnlyList<string> patterns, bool compile = true)
    {
        var regexList = new List<Regex>();

        foreach (var pattern in patterns)
        {
            try
            {
                regexList.Add(new Regex(
                    pattern,
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | (compile ? RegexOptions.Compiled : RegexOptions.None),
                    TestFilterConfiguration.MatchTimeout));
            }
            catch (ArgumentException ex)
            {
                // Surface invalid patterns explicitly: silently dropping the only include filter
                // leaves RequiresDynamicExpansion false, so every test would run unfiltered.
                throw new ArgumentException(
                    $"Invalid --test-name-regex / NEXTUNIT_TEST_NAME_REGEX pattern '{pattern}': {ex.Message}",
                    ex);
            }
        }

        return regexList;
    }

    private static bool LoadIncludeExplicitTests(ICommandLineOptions? commandLineOptions)
    {
        var cliOptionSet = commandLineOptions is not null &&
            commandLineOptions.IsOptionSet(NextUnitCommandLineOptionsProvider.ExplicitOption);

        var explicitEnv = Environment.GetEnvironmentVariable("NEXTUNIT_INCLUDE_EXPLICIT");
        var envVarSet = string.Equals(explicitEnv, "true", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(explicitEnv, "1", StringComparison.OrdinalIgnoreCase);

        return cliOptionSet || envVarSet;
    }

    private static IReadOnlyList<string> GetFilterValues(
        ICommandLineOptions? commandLineOptions,
        string optionName,
        string environmentVariableName)
    {
        // Try CLI arguments first (higher priority)
        if (commandLineOptions is not null
            && commandLineOptions.IsOptionSet(optionName)
            && commandLineOptions.TryGetOptionArgumentList(optionName, out var arguments)
            && arguments is not null)
        {
            return arguments.ToList();
        }

        // Fall back to environment variable
        var envValue = Environment.GetEnvironmentVariable(environmentVariableName);
        if (!string.IsNullOrWhiteSpace(envValue))
        {
            return optionName == NextUnitCommandLineOptionsProvider.TestNameRegexOption
                ? SplitRegexPatterns(envValue)
                : envValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }

        return Array.Empty<string>();
    }

    // Commas separate environment entries only at the top level of a pattern.
    // Leave escapes intact for the regex engine, including a literal comma written as \,.
    private static List<string> SplitRegexPatterns(string value)
    {
        var patterns = new List<string>();
        var start = 0;
        var groups = 0;
        var inClass = false;
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\')
            {
                i++;
                continue;
            }

            if (inClass)
            {
                inClass = value[i] != ']';
                continue;
            }

            switch (value[i])
            {
                case '[':
                    inClass = true;
                    break;
                case '(':
                    groups++;
                    break;
                case ')' when groups > 0:
                    groups--;
                    break;
                case '{':
                    // Skip the comma in {n,m} and {n,}. Literal braces do not group patterns.
                    var end = i + 1;
                    while (end < value.Length && char.IsAsciiDigit(value[end]))
                    {
                        end++;
                    }
                    if (end > i + 1 && end < value.Length && value[end] == ',')
                    {
                        var comma = end++;
                        while (end < value.Length && char.IsAsciiDigit(value[end]))
                        {
                            end++;
                        }
                        if (end < value.Length && value[end] == '}')
                        {
                            i = comma;
                        }
                    }
                    break;
                case ',' when groups == 0:
                    AddPattern(i);
                    start = i + 1;
                    break;
            }
        }
        AddPattern(value.Length);
        return patterns;

        void AddPattern(int end)
        {
            var pattern = value[start..end].Trim();
            if (pattern.Length != 0)
            {
                patterns.Add(pattern);
            }
        }
    }
}
