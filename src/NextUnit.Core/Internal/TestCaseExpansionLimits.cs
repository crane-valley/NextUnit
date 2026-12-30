using System.Globalization;
using NextUnit.Shared;

namespace NextUnit.Internal;

internal static class TestCaseExpansionLimits
{
    public const string EnvironmentVariableName = "NEXTUNIT_MAX_TEST_CASES_PER_METHOD";

    public static int ResolveFromEnvironment(int? registryBaseline) =>
        Resolve(Environment.GetEnvironmentVariable(EnvironmentVariableName), registryBaseline);

    public static void EnsureRepeatIsPositive(string methodName, int? repeatCount)
    {
        if (repeatCount is not { } declared || declared >= 1)
        {
            return;
        }

        throw new InvalidOperationException(string.Create(
            CultureInfo.InvariantCulture,
            $"Test '{methodName}' declares a repeat count of {declared}, which is not positive. A registry emitted by NextUnit cannot report this, so the registry implementation is at fault."));
    }

    public static void EnsureRepeatWithinLimit(string methodName, int? repeatCount, int? registryBaseline)
    {
        EnsureRepeatIsPositive(methodName, repeatCount);

        if (repeatCount is not { } declared)
        {
            return;
        }

        var maxTestCasesPerMethod = ResolveFromEnvironment(registryBaseline);

        if (declared <= maxTestCasesPerMethod)
        {
            return;
        }

        throw new InvalidOperationException(string.Create(
            CultureInfo.InvariantCulture,
            $"Test '{methodName}' repeats {declared} times, which exceeds the limit of {maxTestCasesPerMethod} test cases per test method. Reduce the [Repeat] count, raise the limit for the project with <NextUnitMaxTestCasesPerMethod>, or raise it for this run only with the {EnvironmentVariableName} environment variable."));
    }

    internal static int Resolve(string? rawValue, int? registryBaseline)
    {
        // Checked even when the variable overrides it, or the override would hide a broken registry.
        if (registryBaseline is <= 0)
        {
            throw new InvalidOperationException(string.Create(
                CultureInfo.InvariantCulture,
                $"The generated test registry reports a test case limit of {registryBaseline}, which is not positive. A registry emitted by NextUnit cannot report this, so the registry implementation is at fault."));
        }

        var baseline = registryBaseline ?? TestCaseExpansionPolicy.DefaultMaxTestCasesPerMethod;

        if (TestCaseExpansionPolicy.TryResolve(rawValue, out var cap, baseline))
        {
            return cap;
        }

        // The default is looser than a mistyped bound, so falling back would silently widen discovery.
        throw new InvalidOperationException(string.Create(
            CultureInfo.InvariantCulture,
            $"The {EnvironmentVariableName} value '{rawValue}' is not a positive 32-bit integer. Set it to a value between 1 and {int.MaxValue}, or unset it to use the limit of {baseline} this test project was built with."));
    }
}
