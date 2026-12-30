using Microsoft.CodeAnalysis;

namespace NextUnit.Generator.Helpers;

// A new compilation may change a base class or assembly attribute even when the test declaration
// itself is unchanged, so symbols must not outlive one transform.
internal sealed class TestAttributeSources
{
    private readonly ISymbol[] _levels;

    public TestAttributeSources(IMethodSymbol method)
    {
        Method = method;
        var type = method.ContainingType;
        _levels = method.OverriddenMethod is null && type.TypeKind == TypeKind.Class &&
            type.BaseType?.SpecialType == SpecialType.System_Object
            ? [method, type, type.ContainingAssembly]
            : InheritanceLevels(method, type).ToArray();
    }

    public IMethodSymbol Method { get; }
    public ReadOnlySpan<ISymbol> Levels => _levels.AsSpan(0, _levels.Length - 1);
    public ReadOnlySpan<ISymbol> WithAssembly => _levels;

    public bool IsDeclaredHere(ISymbol level) =>
        SymbolEqualityComparer.Default.Equals(level, Method) ||
        SymbolEqualityComparer.Default.Equals(level, Method.ContainingType);

    // Each declaration stays whole, so a retry budget cannot pick up a policy from another one. Cycles and
    // error types end the walk, because the IDE can supply half-typed code.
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

        yield return typeSymbol.ContainingAssembly;
    }
}
