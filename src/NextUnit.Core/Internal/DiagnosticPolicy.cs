namespace NextUnit.Internal;

internal static class DiagnosticPolicy
{
    // Discovery and execution must use the same names and diagnostics for this loaded assembly.
    internal static bool Shared { get; } =
        (AppContext.TryGetSwitch("NextUnit.SharedDiagnostics", out bool shared) && shared)
        || SharedFromEnvironment();

    internal static bool Structural { get; } =
        Shared || (AppContext.TryGetSwitch("NextUnit.StructuralDiagnostics", out bool enabled) && enabled);

    internal const string Omitted = "Details omitted by NextUnit.SharedDiagnostics.";

    private static bool SharedFromEnvironment()
    {
        var value = Environment.GetEnvironmentVariable("NEXTUNIT_SHARED_DIAGNOSTICS")?.Trim();
        return value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
    }
}
