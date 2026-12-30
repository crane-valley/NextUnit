using Microsoft.VisualStudio.TestPlatform.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Adapter;
using NextUnit.Internal;

namespace NextUnit.TestAdapter;

/// <summary>
/// Factory for creating VSTest TestCase objects from NextUnit test descriptors.
/// </summary>
internal static class VSTestCaseFactory
{
    private static readonly Dictionary<string, TestProperty> _filterProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        ["FullyQualifiedName"] = TestCaseProperties.FullyQualifiedName,
        ["DisplayName"] = TestCaseProperties.DisplayName,
        ["Category"] = RegisterTraitProperty("Category"),
        ["Tag"] = RegisterTraitProperty("Tag"),
        ["SkipReason"] = RegisterTraitProperty("SkipReason")
    };

    internal static IEnumerable<string> SupportedFilterProperties => _filterProperties.Keys;

    internal static TestProperty? GetFilterProperty(string propertyName) =>
        _filterProperties.GetValueOrDefault(propertyName);

    internal static object? GetFilterValue(TestCase testCase, string propertyName)
    {
        if (propertyName.Equals("FullyQualifiedName", StringComparison.OrdinalIgnoreCase))
        {
            return testCase.FullyQualifiedName;
        }

        if (propertyName.Equals("DisplayName", StringComparison.OrdinalIgnoreCase))
        {
            return testCase.DisplayName;
        }

        var values = testCase.Traits
            .Where(trait => trait.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
            .Select(trait => trait.Value)
            .ToArray();
        return values.Length == 0 ? null : values;
    }

    private static TestProperty RegisterTraitProperty(string name) =>
        TestProperty.Register($"NextUnit.{name}", name, typeof(string[]), TestPropertyAttributes.Hidden, typeof(TestCase));

    /// <summary>
    /// Creates a VSTest TestCase from a test descriptor.
    /// </summary>
    /// <param name="descriptor">The test case descriptor.</param>
    /// <param name="source">The source assembly path.</param>
    /// <param name="includeTraits">Include traits on detailed results, including rows first seen during execution.</param>
    /// <returns>A VSTest TestCase object.</returns>
    public static TestCase Create(TestCaseDescriptor descriptor, string source, bool includeTraits = true) =>
        Create(descriptor, source, includeTraits, DiagnosticPolicy.Shared);

    internal static TestCase ForUnresolvedSelection(TestCase selected) =>
        new(selected.FullyQualifiedName, new Uri(NextUnitTestExecutor.ExecutorUri), selected.Source)
        {
            Id = selected.Id,
            DisplayName = selected.FullyQualifiedName,
            CodeFilePath = null,
            LineNumber = 0
        };

    internal static bool Matches(TestCaseDescriptor descriptor, string source, ITestCaseFilterExpression filter)
    {
        // Filters still need the original values, but the case handed to the host can appear in its logs.
        var testCase = Create(descriptor, source);
        var criteria = DiagnosticPolicy.Shared
            ? Create(descriptor, source, includeTraits: true, shared: false)
            : testCase;
        return filter.MatchTestCase(testCase, property => GetFilterValue(criteria, property));
    }

    private static TestCase Create(TestCaseDescriptor descriptor, string source, bool includeTraits, bool shared)
    {
        var testCase = new TestCase(descriptor.Id.Value, new Uri(NextUnitTestExecutor.ExecutorUri), source)
        {
            DisplayName = shared ? descriptor.Id.Value : descriptor.DisplayName,
            CodeFilePath = null,
            LineNumber = 0
        };

        if (includeTraits && !shared)
        {
            AddTraits(testCase, descriptor);
        }

        return testCase;
    }

    /// <summary>
    /// Adds category and tag traits to a test case.
    /// </summary>
    private static void AddTraits(TestCase testCase, TestCaseDescriptor descriptor)
    {
        foreach (var category in descriptor.Categories)
        {
            testCase.Traits.Add(new Trait("Category", category));
        }

        foreach (var tag in descriptor.Tags)
        {
            testCase.Traits.Add(new Trait("Tag", tag));
        }

        if (descriptor.SkipReason is not null)
        {
            testCase.Traits.Add(new Trait("SkipReason", descriptor.SkipReason));
        }

        if (descriptor.IsExplicit)
        {
            testCase.Traits.Add(new Trait("Explicit", "true"));
            if (descriptor.ExplicitReason is not null)
            {
                testCase.Traits.Add(new Trait("ExplicitReason", descriptor.ExplicitReason));
            }
        }
    }
}
