using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace NextUnit.CodeAnalysis.Shared;

internal static class GeneratedRegistryAccess
{
    public static bool CanReachMember(ISymbol member, IAssemblySymbol? compilingAssembly)
    {
        if (compilingAssembly is null)
        {
            return true;
        }

        // A property is read through its getter, which can be less visible than the property.
        if (member is IPropertySymbol property)
        {
            if (property.GetMethod is null || !IsVisibleToAssembly(property.GetMethod, compilingAssembly))
            {
                return false;
            }
        }
        else if (!IsVisibleToAssembly(member, compilingAssembly))
        {
            return false;
        }

        return member.ContainingType is null || CanReachType(member.ContainingType, compilingAssembly);
    }

    // The binder decides, because extern aliases, duplicate references and namespace collisions can all
    // break a name that looks accessible.
    public static bool NameBindsToType(string typeExpression, ITypeSymbol type, SemanticModel? semanticModel)
    {
        if (semanticModel is null)
        {
            return true;
        }

        var name = SyntaxFactory.ParseTypeName(typeExpression);
        if (name.ContainsDiagnostics)
        {
            return false;
        }

        // Position zero, because a global::-rooted name reads through no usings or aliases.
        var bound = semanticModel
            .GetSpeculativeSymbolInfo(0, name, SpeculativeBindingOption.BindAsTypeOrNamespace)
            .Symbol;

        return SymbolEqualityComparer.Default.Equals(bound, type);
    }

    // A speculative model does not report CS0619, and no pragma suppresses that error, so the attribute is
    // read from the symbol.
    public static bool NameSpellsAnErrorObsoleteType(ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol array)
        {
            return NameSpellsAnErrorObsoleteType(array.ElementType);
        }

        if (type is not INamedTypeSymbol namedType)
        {
            return false;
        }

        for (INamedTypeSymbol? current = namedType; current is not null; current = current.ContainingType)
        {
            if (IsObsoleteError(current))
            {
                return true;
            }

            foreach (var typeArgument in current.TypeArguments)
            {
                if (NameSpellsAnErrorObsoleteType(typeArgument))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsObsoleteError(ISymbol symbol)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            // A nested System.Outer.ObsoleteAttribute reports the same namespace as the real one.
            if (attribute.AttributeClass is
                {
                    Name: "ObsoleteAttribute",
                    ContainingType: null,
                    ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true },
                } &&
                attribute.ConstructorArguments.Length > 1 &&
                attribute.ConstructorArguments[1].Value is true)
            {
                return true;
            }
        }

        return false;
    }

    public static bool CanReachType(ITypeSymbol type, IAssemblySymbol? compilingAssembly)
    {
        if (compilingAssembly is null)
        {
            return true;
        }

        // An unresolved type already has its own compiler error.
        if (type.TypeKind == TypeKind.Error)
        {
            return true;
        }

        if (type is IArrayTypeSymbol array)
        {
            return CanReachType(array.ElementType, compilingAssembly);
        }

        if (type is not INamedTypeSymbol namedType)
        {
            return true;
        }

        for (INamedTypeSymbol? current = namedType; current is not null; current = current.ContainingType)
        {
            // A file-local type reports internal accessibility but can only be named in its own file.
            if (current.IsFileLocal)
            {
                return false;
            }

            if (!IsVisibleToAssembly(current, compilingAssembly))
            {
                return false;
            }

            foreach (var typeArgument in current.TypeArguments)
            {
                if (!CanReachType(typeArgument, compilingAssembly))
                {
                    return false;
                }
            }
        }

        return true;
    }

    public static bool IsVisibleToAssembly(ISymbol symbol, IAssemblySymbol compilingAssembly)
    {
        switch (symbol.DeclaredAccessibility)
        {
            case Accessibility.Public:
                return true;

            case Accessibility.Internal:
            case Accessibility.ProtectedOrInternal:
                return SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, compilingAssembly) ||
                    symbol.ContainingAssembly?.GivesAccessTo(compilingAssembly) == true;

            default:
                return false;
        }
    }

}
