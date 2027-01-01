using System.Text.RegularExpressions;

namespace NextUnit.Platform;

internal sealed class TestFilterConfiguration
{
    internal static TimeSpan MatchTimeout { get; } = TimeSpan.FromSeconds(2);
    private IReadOnlyList<string> _testNamePatterns = Array.Empty<string>();
    private IReadOnlyList<Regex> _compiledWildcardPatterns = Array.Empty<Regex>();
    private IReadOnlyList<string> _testClassPatterns = Array.Empty<string>();
    private IReadOnlyList<Regex> _compiledClassPatterns = Array.Empty<Regex>();

    public IReadOnlyList<string> IncludeCategories { get; set; } = Array.Empty<string>();

    public IReadOnlyList<string> ExcludeCategories { get; set; } = Array.Empty<string>();

    public IReadOnlyList<string> IncludeTags { get; set; } = Array.Empty<string>();

    public IReadOnlyList<string> ExcludeTags { get; set; } = Array.Empty<string>();

    public IReadOnlyList<string> TestNamePatterns
    {
        get => _testNamePatterns;
        set
        {
            var patterns = value.ToArray();
            _compiledWildcardPatterns = CompileWildcardPatterns(patterns);
            _testNamePatterns = patterns;
        }
    }

    public IReadOnlyList<string> TestClassPatterns
    {
        get => _testClassPatterns;
        set
        {
            var patterns = value.ToArray();
            _compiledClassPatterns = CompileWildcardPatterns(patterns);
            _testClassPatterns = patterns;
        }
    }

    public IReadOnlyList<Regex> TestNameRegexPatterns { get; set; } = Array.Empty<Regex>();

    public bool IncludeExplicitTests { get; set; }

    public bool RequiresDynamicExpansion => HasRowIncludeFilter || _compiledClassPatterns.Count > 0;

    private bool HasRowIncludeFilter =>
        IncludeCategories.Count > 0 ||
        IncludeTags.Count > 0 ||
        _compiledWildcardPatterns.Count > 0 ||
        TestNameRegexPatterns.Count > 0;

    public bool ShouldExpandDynamicTest(
        IReadOnlyList<string> categories,
        IReadOnlyList<string> tags,
        string testName,
        bool isExplicit = false,
        Type? testClass = null)
    {
        return !IsExcluded(categories, tags, isExplicit) &&
            (HasRowIncludeFilter || _compiledClassPatterns.Count == 0 || MatchesClass(testClass));
    }

    private bool MatchesClass(Type? testClass)
    {
        if (testClass is null || _compiledClassPatterns.Count == 0)
        {
            return false;
        }

        var fullName = (testClass.FullName ?? testClass.Name).Replace('+', '.');
        var path = testClass.Namespace is { } space ? fullName[(space.Length + 1)..] : fullName;
        return Matches(_compiledClassPatterns, fullName, _testClassPatterns) ||
            Matches(_compiledClassPatterns, path, _testClassPatterns) ||
            (testClass.IsNested && Matches(_compiledClassPatterns, testClass.Name, _testClassPatterns));
    }

    private bool IsExcluded(IReadOnlyList<string> categories, IReadOnlyList<string> tags, bool isExplicit) =>
        (isExplicit && !IncludeExplicitTests) ||
        Intersects(categories, ExcludeCategories) || Intersects(tags, ExcludeTags);

    private static bool Intersects(IReadOnlyList<string> values, IReadOnlyList<string> filters)
    {
        if (filters.Count == 0)
        {
            return false;
        }

        for (var i = 0; i < values.Count; i++)
        {
            for (var j = 0; j < filters.Count; j++)
            {
                if (string.Equals(values[i], filters[j], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static bool Matches(IReadOnlyList<Regex> patterns, string name, IReadOnlyList<string>? wildcards = null)
    {
        for (var i = 0; i < patterns.Count; i++)
        {
            try
            {
                if (patterns[i].IsMatch(name))
                {
                    return true;
                }
            }
            catch (RegexMatchTimeoutException ex)
            {
                throw new InvalidOperationException(
                    $"Test filter '{wildcards?[i] ?? patterns[i].ToString()}' timed out after {ex.MatchTimeout} while matching '{name}'.", ex);
            }
        }
        return false;
    }

    public bool ShouldIncludeTest(IReadOnlyList<string> categories, IReadOnlyList<string> tags, string testName, bool isExplicit = false, Type? testClass = null)
    {
        if (IsExcluded(categories, tags, isExplicit))
        {
            return false;
        }
        return !RequiresDynamicExpansion ||
            Intersects(categories, IncludeCategories) || Intersects(tags, IncludeTags) ||
            Matches(_compiledWildcardPatterns, testName, _testNamePatterns) || Matches(TestNameRegexPatterns, testName) ||
            MatchesClass(testClass);
    }

    private static IReadOnlyList<Regex> CompileWildcardPatterns(IReadOnlyList<string> patterns)
    {
        if (patterns.Count == 0)
        {
            return Array.Empty<Regex>();
        }

        return patterns.Select(pattern =>
        {
            var regexPattern = @"\A" + Regex.Escape(pattern)
                .Replace("\\*", ".*")
                .Replace("\\?", ".") + @"\z";

            return new Regex(regexPattern,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.Compiled,
                MatchTimeout);
        }).ToList();
    }
}
