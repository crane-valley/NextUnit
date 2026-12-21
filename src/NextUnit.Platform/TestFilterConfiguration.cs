using System.Text.RegularExpressions;

namespace NextUnit.Platform;

/// <summary>
/// Contains filter configuration for test execution.
/// </summary>
internal sealed class TestFilterConfiguration
{
    internal static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(2);
    private IReadOnlyList<string> _testNamePatterns = Array.Empty<string>();
    private IReadOnlyList<Regex> _compiledWildcardPatterns = Array.Empty<Regex>();

    /// <summary>
    /// Gets or sets the categories to include. Only tests with at least one of these categories will run.
    /// </summary>
    public IReadOnlyList<string> IncludeCategories { get; set; } = Array.Empty<string>();

    /// <summary>
    /// Gets or sets the categories to exclude. Tests with any of these categories will not run.
    /// </summary>
    public IReadOnlyList<string> ExcludeCategories { get; set; } = Array.Empty<string>();

    /// <summary>
    /// Gets or sets the tags to include. Only tests with at least one of these tags will run.
    /// </summary>
    public IReadOnlyList<string> IncludeTags { get; set; } = Array.Empty<string>();

    /// <summary>
    /// Gets or sets the tags to exclude. Tests with any of these tags will not run.
    /// </summary>
    public IReadOnlyList<string> ExcludeTags { get; set; } = Array.Empty<string>();

    /// <summary>
    /// Gets or sets the test name patterns to include (supports * and ? wildcards).
    /// Patterns are compiled to regex on assignment for better performance.
    /// </summary>
    public IReadOnlyList<string> TestNamePatterns
    {
        get => _testNamePatterns;
        set
        {
            _testNamePatterns = value;
            _compiledWildcardPatterns = CompileWildcardPatterns(value);
        }
    }

    /// <summary>
    /// Gets or sets the test name regular expression patterns to include.
    /// </summary>
    public IReadOnlyList<Regex> TestNameRegexPatterns { get; set; } = Array.Empty<Regex>();

    /// <summary>
    /// Gets or sets a value indicating whether explicit tests should be included.
    /// When <c>true</c>, tests marked with [Explicit] attribute will be executed.
    /// Default is <c>false</c>.
    /// </summary>
    public bool IncludeExplicitTests { get; set; }

    /// <summary>
    /// Gets a value indicating whether dynamic data sources must be expanded before include filters
    /// can be evaluated against row-level names, categories, or tags.
    /// </summary>
    public bool RequiresDynamicExpansion =>
        IncludeCategories.Count > 0 ||
        IncludeTags.Count > 0 ||
        _compiledWildcardPatterns.Count > 0 ||
        TestNameRegexPatterns.Count > 0;

    /// <summary>
    /// Determines whether a dynamic data source should be expanded before row-level filtering.
    /// </summary>
    public bool ShouldExpandDynamicTest(
        IReadOnlyList<string> categories,
        IReadOnlyList<string> tags,
        string testName,
        bool isExplicit = false)
    {
        return !IsExcluded(categories, tags, isExplicit);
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

    private static bool Matches(IReadOnlyList<Regex> patterns, string name)
    {
        for (var i = 0; i < patterns.Count; i++)
        {
            if (patterns[i].IsMatch(name))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Determines whether a test should be included based on the filter configuration.
    /// </summary>
    /// <param name="categories">The categories assigned to the test.</param>
    /// <param name="tags">The tags assigned to the test.</param>
    /// <param name="testName">The full name of the test.</param>
    /// <param name="isExplicit">Whether the test is marked with [Explicit] attribute.</param>
    /// <returns><c>true</c> if the test should be included; otherwise, <c>false</c>.</returns>
    public bool ShouldIncludeTest(IReadOnlyList<string> categories, IReadOnlyList<string> tags, string testName, bool isExplicit = false)
    {
        if (IsExcluded(categories, tags, isExplicit))
        {
            return false;
        }
        return !RequiresDynamicExpansion ||
            Intersects(categories, IncludeCategories) || Intersects(tags, IncludeTags) ||
            Matches(_compiledWildcardPatterns, testName) || Matches(TestNameRegexPatterns, testName);
    }

    /// <summary>
    /// Compiles wildcard patterns (* and ?) to cached regex objects.
    /// </summary>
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
