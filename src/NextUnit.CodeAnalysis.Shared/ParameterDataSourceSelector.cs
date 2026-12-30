using Microsoft.CodeAnalysis;

namespace NextUnit.CodeAnalysis.Shared;

internal enum ParameterDataSourceAttributeKind
{
    None,
    Values,
    ValuesFromMember,
    ValuesFrom
}

// Shared, so the analyzers judge the same attribute that the generator reads.
internal static class ParameterDataSourceSelector
{
    public static (ParameterDataSourceAttributeKind Kind, AttributeData? Attribute) Select(IParameterSymbol parameter)
    {
        foreach (var attribute in parameter.GetAttributes())
        {
            var kind = Classify(attribute);
            if (kind != ParameterDataSourceAttributeKind.None)
            {
                return (kind, attribute);
            }
        }

        return (ParameterDataSourceAttributeKind.None, null);
    }

    public static bool AnyParameterHasDataSource(IMethodSymbol method)
    {
        foreach (var parameter in method.Parameters)
        {
            if (Select(parameter).Kind != ParameterDataSourceAttributeKind.None)
            {
                return true;
            }
        }

        return false;
    }

    private static ParameterDataSourceAttributeKind Classify(AttributeData attribute)
    {
        if (IsNonGenericNextUnitAttribute(attribute, NextUnitAttributeNames.SimpleNames.Values) &&
            attribute.ConstructorArguments.Length > 0 &&
            attribute.ConstructorArguments[0].Kind == TypedConstantKind.Array)
        {
            return ParameterDataSourceAttributeKind.Values;
        }

        if (IsNonGenericNextUnitAttribute(attribute, NextUnitAttributeNames.SimpleNames.ValuesFromMember) &&
            attribute.ConstructorArguments.Length > 0 &&
            attribute.ConstructorArguments[0].Value is string memberName &&
            !string.IsNullOrEmpty(memberName))
        {
            return ParameterDataSourceAttributeKind.ValuesFromMember;
        }

        return ClassDataSourceAttributeMatcher.GetValuesFromType(attribute) is not null
            ? ParameterDataSourceAttributeKind.ValuesFrom
            : ParameterDataSourceAttributeKind.None;
    }

    // The generic siblings mean something else, and a nested type reports its container's namespace.
    private static bool IsNonGenericNextUnitAttribute(AttributeData attribute, string simpleName) =>
        attribute.AttributeClass is
        {
            Arity: 0,
            ContainingType: null,
            ContainingNamespace:
            {
                Name: NextUnitAttributeNames.Namespace,
                ContainingNamespace.IsGlobalNamespace: true
            }
        } attributeClass &&
        attributeClass.Name == simpleName;
}
