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
        var lastEscapeEnd = 0;
        var groups = new Stack<bool>();
        var ignoreWhitespace = false;
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\')
            {
                i = SkipEscape(value, i);
                lastEscapeEnd = i + 1;
                continue;
            }

            switch (value[i])
            {
                case '[':
                    i = SkipCharacterClass(value, i);
                    break;
                case '#' when ignoreWhitespace:
                    i = SkipComment(value, i, '\n');
                    break;
                case '(' when value.AsSpan(i).StartsWith("(?#", StringComparison.Ordinal):
                    i = SkipComment(value, i, ')');
                    break;
                case '(':
                    groups.Push(ignoreWhitespace);
                    if (i + 1 < value.Length && value[i + 1] == '?')
                    {
                        var end = ReadOptions(value, i + 2, ref ignoreWhitespace);
                        if (end < value.Length && value[end] == ')')
                        {
                            // A standalone (?x) changes the rest of the enclosing group.
                            groups.Pop();
                            i = end;
                        }
                    }
                    break;
                case ')' when groups.Count > 0:
                    ignoreWhitespace = groups.Pop();
                    break;
                case '{':
                    i = SkipQuantifier(value, i);
                    break;
                case ',' when groups.Count == 0:
                    AddPattern(i);
                    start = i + 1;
                    ignoreWhitespace = false;
                    break;
            }
        }
        AddPattern(value.Length);
        return patterns;

        void AddPattern(int end)
        {
            var raw = value.AsSpan(start, end - start);
            // A trailing escaped space belongs to the pattern. The backslash in \c\ is itself data.
            var length = Math.Max(raw.TrimEnd().Length, lastEscapeEnd - start);
            var pattern = raw[..length].TrimStart().ToString();
            if (pattern.Length != 0)
            {
                patterns.Add(pattern);
            }
        }
    }

    // The third character in \cX may be a bracket or a backslash. Leave validation to Regex.
    private static int SkipEscape(string value, int start) =>
        start + 2 < value.Length && value[start + 1] == 'c'
            ? start + 2
            : Math.Min(start + 1, value.Length - 1);

    private static int SkipCharacterClass(string value, int start)
    {
        var depth = 1;
        var first = start + 1;
        for (var i = first; i < value.Length; i++)
        {
            if (i == first && value[i] == '^')
            {
                first++;
                i++;
                if (i == value.Length)
                {
                    break;
                }
            }
            if (value[i] == '\\')
            {
                i = SkipEscape(value, i);
            }
            else if (i > first && value[i] == ']' && --depth == 0)
            {
                return i;
            }
            else if (i > first && value[i] == '-' && i + 1 < value.Length && value[i + 1] == '[')
            {
                // Only subtraction starts a nested class. The first ] after [ or [^ is literal.
                depth++;
                first = i + 2;
                i++;
            }
        }
        return value.Length - 1;
    }

    private static int SkipComment(string value, int start, char terminator)
    {
        var end = value.IndexOf(terminator, start + 1);
        return end >= 0 ? end : value.Length - 1;
    }

    private static int ReadOptions(string value, int index, ref bool ignoreWhitespace)
    {
        var enable = true;
        while (index < value.Length)
        {
            switch (char.ToLowerInvariant(value[index]))
            {
                case '-':
                    enable = false;
                    break;
                case '+':
                    enable = true;
                    break;
                case 'x':
                    ignoreWhitespace = enable;
                    break;
                case 'i' or 'm' or 'n' or 's':
                    break;
                default:
                    return index;
            }
            index++;
        }
        return index;
    }

    private static int SkipQuantifier(string value, int start)
    {
        // Only a complete {n,m} or {n,} quantifier protects its comma.
        var end = start + 1;
        while (end < value.Length && char.IsAsciiDigit(value[end]))
        {
            end++;
        }
        if (end == start + 1 || end == value.Length || value[end] != ',')
        {
            return start;
        }
        end++;
        while (end < value.Length && char.IsAsciiDigit(value[end]))
        {
            end++;
        }
        return end < value.Length && value[end] == '}' ? end : start;
    }
}
