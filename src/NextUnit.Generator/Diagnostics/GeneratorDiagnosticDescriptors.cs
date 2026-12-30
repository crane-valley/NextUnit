using Microsoft.CodeAnalysis;

namespace NextUnit.Generator.Diagnostics;

// Users pin these IDs and messages in suppressions. Never renumber or reword one; add a new descriptor.
internal static class GeneratorDiagnosticDescriptors
{
    private const string Category = "NextUnit";

    public static readonly DiagnosticDescriptor DependencyCycle = Error(
        "NEXTUNIT001",
        "Dependency cycle detected",
        "Test '{0}' has a circular dependency");

    public static readonly DiagnosticDescriptor UnresolvedDependency = Warning(
        "NEXTUNIT002",
        "Unresolved test dependency",
        "Test '{0}' depends on '{1}' which does not exist");

    public static readonly DiagnosticDescriptor ArgumentsWithTestData = Warning(
        "NEXTUNIT003",
        "Conflicting test data attributes",
        "Test '{0}' has both [Arguments] and [TestData] attributes. [Arguments] will be ignored and only [TestData] will be processed. Remove one of them to avoid confusion.");

    public static readonly DiagnosticDescriptor MatrixWithArguments = Error(
        "NEXTUNIT004",
        "Conflicting test data attributes",
        "Test '{0}' has both [Matrix] and [Arguments] attributes. Use only one approach for parameterizing tests.");

    public static readonly DiagnosticDescriptor MatrixWithTestData = Error(
        "NEXTUNIT005",
        "Conflicting test data attributes",
        "Test '{0}' has both [Matrix] and [TestData] attributes. Use only one approach for parameterizing tests.");

    public static readonly DiagnosticDescriptor IncompleteMatrixParameters = Error(
        "NEXTUNIT006",
        "Incomplete matrix parameters",
        "Test '{0}' has {1} parameters but only {2} have [Matrix] attributes. All parameters must have [Matrix] when using matrix tests.");

    public static readonly DiagnosticDescriptor MatrixExclusionValueCountMismatch = Error(
        "NEXTUNIT007",
        "Matrix exclusion parameter count mismatch",
        "Test '{0}' has [MatrixExclusion] with {1} values but the test has {2} matrix parameters.");

    public static readonly DiagnosticDescriptor ClassDataSourceWithOtherSources = Warning(
        "NEXTUNIT008",
        "Conflicting test data attributes",
        "Test '{0}' has [ClassDataSource] with other data source attributes. Only [ClassDataSource] will be processed.");

    public static readonly DiagnosticDescriptor MissingKeyForKeyedClassDataSource = Error(
        "NEXTUNIT009",
        "Missing Key for Keyed ClassDataSource",
        "Test '{0}' uses ClassDataSource with SharedType.Keyed but no Key is specified.");

    public static readonly DiagnosticDescriptor ParameterSourcesWithOtherSources = Warning(
        "NEXTUNIT010",
        "Conflicting test data attributes",
        "Test '{0}' uses parameter-level data sources ([Values], [ValuesFromMember], [ValuesFrom]) with other data source attributes. Only parameter-level sources will be processed.");

    public static readonly DiagnosticDescriptor IncompleteParameterDataSources = Error(
        "NEXTUNIT011",
        "Incomplete parameter data sources",
        "Test '{0}' has {1} parameters but only {2} have data source attributes ([Values], [ValuesFromMember], or [ValuesFrom]). All parameters must have a data source when using combined data sources (CancellationToken excluded).");

    public static readonly DiagnosticDescriptor MissingKeyForKeyedValuesFrom = Error(
        "NEXTUNIT012",
        "Missing Key for Keyed ValuesFrom",
        "Test '{0}' uses [ValuesFrom] with SharedType.Keyed on parameter '{1}' but no Key is specified.");

    // Not configurable: the method is also dropped from the registry, so a suppressed report would hide that.
    public static readonly DiagnosticDescriptor TestCaseExpansionLimitExceeded = Create(
        "NEXTUNIT013",
        "Test case expansion limit exceeded",
        "Test '{0}' expands to {1} test cases, which exceeds the limit of {2}. Reduce the [Matrix], [Arguments], [Repeat], or [Values] values, or raise the limit with <NextUnitMaxTestCasesPerMethod> in the project file.",
        DiagnosticSeverity.Error,
        WellKnownDiagnosticTags.NotConfigurable);

    // Not configurable: suppressing it would silently replace a mistyped cap with the looser default.
    public static readonly DiagnosticDescriptor TestCaseExpansionLimitOverrideUnusable = Create(
        "NEXTUNIT014",
        "Test case expansion limit override is unusable",
        "The <NextUnitMaxTestCasesPerMethod> value '{0}' is not a positive 32-bit integer. Set it to a value between 1 and 2147483647, or remove the property to use the default limit of {1}.",
        DiagnosticSeverity.Error,
        WellKnownDiagnosticTags.NotConfigurable);

    // Not configurable: the hook is also dropped from the registry, so a suppressed report would hide that.
    public static readonly DiagnosticDescriptor LifecycleMethodNotAccessible = Create(
        "NEXTUNIT015",
        "Lifecycle method is not accessible to generated code",
        "Lifecycle method '{0}.{1}' is not accessible from the generated test registry; make it public, or internal in the test assembly.",
        DiagnosticSeverity.Error,
        WellKnownDiagnosticTags.NotConfigurable);

    public static readonly DiagnosticDescriptor InheritedTypeNotAccessible = Create(
        "NEXTUNIT016",
        "Attribute type is not accessible to generated code",
        "Test '{0}' uses type '{1}', which is not accessible from the generated test registry; make it public, or internal in the test assembly.",
        DiagnosticSeverity.Error,
        WellKnownDiagnosticTags.NotConfigurable);

    // Separate from NEXTUNIT015, whose advice C# rejects here: an explicit implementation takes no modifier.
    public static readonly DiagnosticDescriptor LifecycleMethodIsExplicitInterfaceImplementation = Create(
        "NEXTUNIT017",
        "Lifecycle method is an explicit interface implementation",
        "Lifecycle method '{1}' on '{0}' is an explicit interface implementation, which the generated test registry cannot call. Declare it as an ordinary public method so it implements the interface member implicitly.",
        DiagnosticSeverity.Error,
        WellKnownDiagnosticTags.NotConfigurable);

    public static readonly DiagnosticDescriptor DuplicateCaseId = Create(
        "NEXTUNIT018",
        "Test case identifier collision",
        "Test '{0}' produces duplicate case identifiers. Remove the duplicate key or source, or rename the conflicting overload.",
        DiagnosticSeverity.Error,
        WellKnownDiagnosticTags.NotConfigurable);

    public static readonly DiagnosticDescriptor MissingPlatform = Error(
        "NEXTUNIT019",
        "Missing test application dependencies",
        "Reference NextUnit.Platform to generate a test entry point, or provide your own Main method.");

    public static readonly DiagnosticDescriptor InvalidDataKey = Create(
        "NEXTUNIT020",
        "Invalid keyed test case",
        "Test '{0}' requires a [KeyedData] key of 1 to 64 ASCII letters, digits, underscores or hyphens.",
        DiagnosticSeverity.Error,
        WellKnownDiagnosticTags.NotConfigurable);

    public static readonly DiagnosticDescriptor InvalidKeyedDataMethod = Create(
        "NEXTUNIT021",
        "Invalid keyed test method",
        "Test '{0}' must use [KeyedData] alone with one string parameter and an optional trailing CancellationToken, both by value.",
        DiagnosticSeverity.Error,
        WellKnownDiagnosticTags.NotConfigurable);

    private static DiagnosticDescriptor Error(string id, string title, string messageFormat) =>
        Create(id, title, messageFormat, DiagnosticSeverity.Error);

    private static DiagnosticDescriptor Warning(string id, string title, string messageFormat) =>
        Create(id, title, messageFormat, DiagnosticSeverity.Warning);

    private static DiagnosticDescriptor Create(
        string id,
        string title,
        string messageFormat,
        DiagnosticSeverity severity,
        params string[] customTags) =>
        new(id, title, messageFormat, Category, severity, isEnabledByDefault: true, customTags: customTags);
}
