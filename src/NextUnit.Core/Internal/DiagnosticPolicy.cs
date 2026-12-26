namespace NextUnit.Internal;

internal static class DiagnosticPolicy
{
    // Discovery and execution must use the same names and diagnostics for this loaded assembly.
    internal static bool Structural { get; } =
        AppContext.TryGetSwitch("NextUnit.StructuralDiagnostics", out bool enabled) && enabled;
}
