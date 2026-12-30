using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace NextUnit.CodeAnalysis.Shared;

// Shared, because the rule for an unreachable T must select exactly the attributes the generator emits.
internal static class ClassDataSourceAttributeMatcher
{
    public static ImmutableArray<ITypeSymbol> GetClassDataSourceTypes(AttributeData attribute) =>
        IsGenericNextUnitAttribute(attribute, NextUnitAttributeNames.SimpleNames.ClassDataSource)
            ? attribute.AttributeClass!.TypeArguments
            : ImmutableArray<ITypeSymbol>.Empty;

    public static ITypeSymbol? GetValuesFromType(AttributeData attribute) =>
        IsGenericNextUnitAttribute(attribute, NextUnitAttributeNames.SimpleNames.ValuesFrom)
            ? attribute.AttributeClass!.TypeArguments[0]
            : null;

    // A nested type reports the namespace of its outermost container, so ContainingType is compared too.
    private static bool IsGenericNextUnitAttribute(AttributeData attribute, string simpleName) =>
        attribute.AttributeClass is
        {
            IsGenericType: true,
            ContainingType: null,
            ContainingNamespace:
            {
                Name: NextUnitAttributeNames.Namespace,
                ContainingNamespace.IsGlobalNamespace: true
            }
        } attributeClass &&
        attributeClass.Name == simpleName;
}
