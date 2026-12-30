using Microsoft.CodeAnalysis;

namespace NextUnit.CodeAnalysis.Shared;

// Symbol names, because ToDisplayString allocates for every attribute in the compilation.
internal static class RetryAttributeMatcher
{
    public static bool IsRetry(AttributeData attribute) =>
        IsPlainRetry(attribute) || GetPolicyType(attribute) is not null;

    public static bool IsPlainRetry(AttributeData attribute) =>
        attribute.AttributeClass is { Arity: 0 } attributeClass && IsRetryNamed(attributeClass);

    public static ITypeSymbol? GetPolicyType(AttributeData attribute)
    {
        if (attribute.AttributeClass is not { IsGenericType: true } attributeClass)
        {
            return null;
        }

        var constructedFrom = attributeClass.ConstructedFrom;
        return constructedFrom.Arity == 1 && IsRetryNamed(constructedFrom)
            ? attributeClass.TypeArguments[0]
            : null;
    }

    private static bool IsRetryNamed(INamedTypeSymbol type) =>
        type is
        {
            Name: NextUnitAttributeNames.SimpleNames.Retry,
            ContainingNamespace:
            {
                Name: NextUnitAttributeNames.Namespace,
                ContainingNamespace.IsGlobalNamespace: true
            }
        };
}
