using Microsoft.VisualStudio.TestPlatform.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Adapter;
using NextUnit.Internal;

namespace NextUnit.TestAdapter;

/// <summary>
/// Factory for creating VSTest TestCase objects from NextUnit test descriptors.
/// </summary>
internal static class VSTestCaseFactory
{
    private static readonly Uri _executorUri = new(NextUnitTestExecutor.ExecutorUri);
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

    private static object? GetFilterValue(TestCase testCase, string propertyName)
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
    /// <returns>A VSTest TestCase object.</returns>
    public static TestCase Create(TestCaseDescriptor descriptor, string source) =>
        DiagnosticPolicy.Shared ? CreateShared(descriptor.Id.Value, source) : CreateDetailed(descriptor, source);

    internal static TestCase CreateShared(string uid, string source) => CreateCase(uid, uid, source);

    internal static TestCase ForUnresolvedSelection(TestCase selected)
    {
        var test = CreateShared(selected.FullyQualifiedName, selected.Source);
        test.Id = selected.Id;
        return test;
    }

    internal static bool Matches(TestCaseDescriptor descriptor, string source, ITestCaseFilterExpression filter)
    {
        if (DiagnosticPolicy.Shared)
        {
            // The host can retain the case for logging. Only the filter callback needs private labels.
            var test = CreateShared(descriptor.Id.Value, source);
            return filter.MatchTestCase(test, new FilterValues(descriptor).Get);
        }

        var detailed = CreateDetailed(descriptor, source);
        return filter.MatchTestCase(detailed, property => GetFilterValue(detailed, property));
    }

    private sealed class FilterValues
    {
        private readonly string _uid;
        private readonly string _displayName;
        private readonly Dictionary<string, List<string>> _traits = new(StringComparer.OrdinalIgnoreCase);

        public FilterValues(TestCaseDescriptor test)
        {
            _uid = test.Id.Value;
            _displayName = string.IsNullOrEmpty(test.DisplayName) ? _uid : test.DisplayName;
            AddTraits(test, this, static (filter, name, value) => filter.Add(name, value));
        }

        private void Add(string name, string value)
        {
            if (!_traits.TryGetValue(name, out var values))
            {
                _traits[name] = values = [];
            }
            values.Add(value);
        }

        public object? Get(string property)
        {
            if (property.Equals("FullyQualifiedName", StringComparison.OrdinalIgnoreCase))
            {
                return _uid;
            }

            return property.Equals("DisplayName", StringComparison.OrdinalIgnoreCase)
                ? _displayName
                : _traits.GetValueOrDefault(property)?.ToArray();
        }
    }

    private static TestCase CreateCase(string uid, string displayName, string source) =>
        new(uid, _executorUri, source)
        {
            DisplayName = displayName,
            CodeFilePath = null,
            LineNumber = 0
        };

    internal static TestCase CreateDetailed(TestCaseDescriptor descriptor, string source)
    {
        var testCase = CreateCase(descriptor.Id.Value, descriptor.DisplayName, source);
        AddTraits(descriptor, testCase, static (test, name, value) => test.Traits.Add(name, value));

        return testCase;
    }

    /// <summary>
    /// Keeps the trait names, order and duplicates identical for VSTest and its filter.
    /// </summary>
    private static void AddTraits<T>(TestCaseDescriptor descriptor, T target, Action<T, string, string> add)
    {
        foreach (var category in descriptor.Categories)
        {
            add(target, "Category", category);
        }

        foreach (var tag in descriptor.Tags)
        {
            add(target, "Tag", tag);
        }

        if (descriptor.SkipReason is not null)
        {
            add(target, "SkipReason", descriptor.SkipReason);
        }

        if (descriptor.IsExplicit)
        {
            add(target, "Explicit", "true");
            if (descriptor.ExplicitReason is not null)
            {
                add(target, "ExplicitReason", descriptor.ExplicitReason);
            }
        }
    }
}
