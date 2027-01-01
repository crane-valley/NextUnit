namespace NextUnit.Platform.Tests;

// The constructor reads process-wide environment variables.
internal static class FilterEnvironmentConstraint
{
    public const string Key = "NextUnit.FilterEnvironment";

    public static NextUnitFramework CreateFramework(
        NextUnitFrameworkCapabilities? capabilities = null,
        string? includeCategory = null,
        string? excludeCategory = null,
        string? namePattern = null,
        IServiceProvider? services = null,
        string? nameRegex = null,
        string? classPattern = null)
    {
        using var include = EnvironmentVariableGuard.Set("NEXTUNIT_INCLUDE_CATEGORIES", includeCategory);
        using var exclude = EnvironmentVariableGuard.Set("NEXTUNIT_EXCLUDE_CATEGORIES", excludeCategory);
        using var includeTags = EnvironmentVariableGuard.Set("NEXTUNIT_INCLUDE_TAGS", null);
        using var excludeTags = EnvironmentVariableGuard.Set("NEXTUNIT_EXCLUDE_TAGS", null);
        using var classes = EnvironmentVariableGuard.Set("NEXTUNIT_TEST_CLASS", classPattern);
        using var names = EnvironmentVariableGuard.Set("NEXTUNIT_TEST_NAME", namePattern);
        using var regex = EnvironmentVariableGuard.Set("NEXTUNIT_TEST_NAME_REGEX", nameRegex);
        using var explicitTests = EnvironmentVariableGuard.Set("NEXTUNIT_INCLUDE_EXPLICIT", null);
        return new NextUnitFramework(capabilities!, services ?? new NullServiceProvider());
    }
}
