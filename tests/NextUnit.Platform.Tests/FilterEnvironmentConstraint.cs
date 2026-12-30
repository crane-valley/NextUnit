namespace NextUnit.Platform.Tests;

/// <summary>
/// Names the <c>[NotInParallel]</c> constraint shared by every test that constructs a
/// <see cref="NextUnitFramework"/> or mutates a filter environment variable.
/// </summary>
/// <remarks>
/// The framework constructor loads its filter configuration from process-wide environment variables,
/// so tests that install deliberately invalid values and tests that clear the ambient filters
/// cannot run at the same time. Sharing one constraint key serializes exactly those tests.
/// </remarks>
internal static class FilterEnvironmentConstraint
{
    public const string Key = "NextUnit.FilterEnvironment";

    // The outer test runner may itself have been selected by a filter.
    public static NextUnitFramework CreateFramework(
        NextUnitFrameworkCapabilities? capabilities = null,
        string? includeCategory = null,
        string? excludeCategory = null,
        string? namePattern = null,
        IServiceProvider? services = null,
        string? nameRegex = null)
    {
        using var include = EnvironmentVariableGuard.Set("NEXTUNIT_INCLUDE_CATEGORIES", includeCategory);
        using var exclude = EnvironmentVariableGuard.Set("NEXTUNIT_EXCLUDE_CATEGORIES", excludeCategory);
        using var includeTags = EnvironmentVariableGuard.Set("NEXTUNIT_INCLUDE_TAGS", null);
        using var excludeTags = EnvironmentVariableGuard.Set("NEXTUNIT_EXCLUDE_TAGS", null);
        using var names = EnvironmentVariableGuard.Set("NEXTUNIT_TEST_NAME", namePattern);
        using var regex = EnvironmentVariableGuard.Set("NEXTUNIT_TEST_NAME_REGEX", nameRegex);
        using var explicitTests = EnvironmentVariableGuard.Set("NEXTUNIT_INCLUDE_EXPLICIT", null);
        return new NextUnitFramework(capabilities!, services ?? new NullServiceProvider());
    }
}
