using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace NextUnit.Generator.Helpers;

// Keep symbols local to a single transform. A new compilation may change a base class
// or assembly attribute even when the test declaration itself is unchanged.
internal readonly struct TestAttributeSources
{
    public TestAttributeSources(IMethodSymbol method)
    {
        Method = method;
        var type = method.ContainingType;
        Levels = method.OverriddenMethod is null && type.TypeKind == TypeKind.Class &&
            type.BaseType?.SpecialType == SpecialType.System_Object
            ? ImmutableArray.Create<ISymbol>(method, type)
            : InheritanceLevels(method, type).ToImmutableArray();
        WithAssembly = type.ContainingAssembly is { } assembly ? Levels.Add(assembly) : Levels;
    }

    public IMethodSymbol Method { get; }
    public ImmutableArray<ISymbol> Levels { get; }
    public ImmutableArray<ISymbol> WithAssembly { get; }

    public bool IsDeclaredHere(ISymbol level) =>
        SymbolEqualityComparer.Default.Equals(level, Method) ||
        SymbolEqualityComparer.Default.Equals(level, Method.ContainingType);

    // Visit overrides before base classes, nearest first. Keep each declaration whole so a
    // retry budget cannot pick up a policy from a different declaration. Interfaces can
    // have multiple equally near declarations, so only the base class chain applies.
    // Stop at cycles and error types because the IDE can supply incomplete code.
    private static IEnumerable<ISymbol> InheritanceLevels(
        IMethodSymbol methodSymbol,
        INamedTypeSymbol typeSymbol)
    {
        var visited = new HashSet<ISymbol>(SymbolEqualityComparer.Default);

        for (IMethodSymbol? method = methodSymbol;
             method is not null && visited.Add(method);
             method = method.OverriddenMethod)
        {
            yield return method;
        }

        for (INamedTypeSymbol? type = typeSymbol;
             type is not null &&
                 type.SpecialType != SpecialType.System_Object &&
                 type.TypeKind != TypeKind.Error &&
                 visited.Add(type);
             type = type.BaseType)
        {
            yield return type;
        }
    }
}
