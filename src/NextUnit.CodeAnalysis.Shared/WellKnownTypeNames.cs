using Microsoft.CodeAnalysis;

namespace NextUnit.CodeAnalysis.Shared;

/// <summary>
/// BCL type names the source generator and the analyzers both match against.
/// </summary>
internal static class WellKnownTypeNames
{
    public static bool IsCancellationToken(ITypeSymbol type) =>
        type is INamedTypeSymbol
        {
            Name: "CancellationToken",
            Arity: 0,
            ContainingType: null,
            ContainingNamespace:
            {
                Name: "Threading",
                ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true }
            }
        };

    public const string Task = "System.Threading.Tasks.Task";
    public const string GenericTask = "System.Threading.Tasks.Task`1";
    public const string ValueTask = "System.Threading.Tasks.ValueTask";
    public const string GenericValueTask = "System.Threading.Tasks.ValueTask`1";
    public const string AsyncEnumerable = "System.Collections.Generic.IAsyncEnumerable`1";
}
