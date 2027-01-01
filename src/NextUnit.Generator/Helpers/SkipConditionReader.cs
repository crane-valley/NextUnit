using Microsoft.CodeAnalysis;
using NextUnit.CodeAnalysis.Shared;
using NextUnit.Generator.Builders;
using NextUnit.Generator.Formatters;

namespace NextUnit.Generator.Helpers;

internal static class SkipConditionReader
{
    public static string? Read(TestAttributeSources sources, SemanticModel semanticModel, ref string? unreachableType)
    {
        List<string>? conditions = null;
        foreach (var level in sources.Levels)
        {
            foreach (var attribute in level.GetAttributes())
            {
                if (attribute.AttributeConstructor is not { } constructor || !IsSkipCondition(attribute.AttributeClass!))
                {
                    continue;
                }

                if (FindUnreachableType(attribute, constructor, semanticModel) is { } type)
                {
                    unreachableType ??= type.ToDisplayString(AttributeHelper.FullyQualifiedTypeFormat);
                    continue;
                }

                (conditions ??= []).Add(Construct(attribute, constructor) + ".GetSkipReason()");
            }
        }

        return conditions is null ? null : string.Join(" ?? ", conditions);
    }

    private static bool IsSkipCondition(INamedTypeSymbol type)
    {
        for (var current = type.BaseType; current is { SpecialType: SpecialType.None }; current = current.BaseType)
        {
            if (current is
                {
                    Name: NextUnitAttributeNames.SimpleNames.SkipCondition,
                    Arity: 0,
                    ContainingType: null,
                    ContainingNamespace: { Name: NextUnitAttributeNames.Namespace, ContainingNamespace.IsGlobalNamespace: true }
                })
            {
                return true;
            }
        }

        return false;
    }

    private static ITypeSymbol? FindUnreachableType(AttributeData attribute, IMethodSymbol constructor, SemanticModel semanticModel)
    {
        var assembly = semanticModel.Compilation.Assembly;
        var type = attribute.AttributeClass!;
        if (!GeneratedRegistryAccess.CanReachMember(constructor, assembly) ||
            !GeneratedRegistryAccess.NameBindsToType(type.ToDisplayString(AttributeHelper.TypeExpressionFormat), type, semanticModel))
        {
            return type;
        }

        return attribute.ConstructorArguments
            .Concat(attribute.NamedArguments.Select(static argument => argument.Value))
            .SelectMany(MentionedTypes)
            .FirstOrDefault(mentioned => !GeneratedRegistryAccess.CanReachType(mentioned, assembly));
    }

    private static IEnumerable<ITypeSymbol> MentionedTypes(TypedConstant constant)
    {
        if (constant.Type is { } type)
        {
            yield return type;
        }

        if (constant is { Kind: TypedConstantKind.Type, Value: ITypeSymbol value })
        {
            yield return value;
        }

        if (constant is { Kind: TypedConstantKind.Array, IsNull: false })
        {
            foreach (var mentioned in constant.Values.SelectMany(MentionedTypes))
            {
                yield return mentioned;
            }
        }
    }

    private static string Construct(AttributeData attribute, IMethodSymbol constructor)
    {
        var arguments = attribute.ConstructorArguments.Select((value, index) => Typed(value, constructor.Parameters[index].Type));
        var text = $"new {attribute.AttributeClass!.ToDisplayString(AttributeHelper.TypeExpressionFormat)}({string.Join(", ", arguments)})";
        if (attribute.NamedArguments.IsEmpty)
        {
            return text;
        }

        var members = attribute.NamedArguments.Select(static argument =>
            $"{CodeBuilder.EscapeIdentifier(argument.Key)} = {ArgumentFormatter.FormatArgumentValue(argument.Value, argument.Value.Type)}");
        return $"{text} {{ {string.Join(", ", members)} }}";
    }

    // Without the parameter type, null or a boxed constant could select another constructor than the attribute did.
    private static string Typed(TypedConstant value, ITypeSymbol parameterType)
    {
        var type = parameterType.ToDisplayString(AttributeHelper.TypeExpressionFormat);
        if (value.IsNull)
        {
            return $"default({type})";
        }

        var literal = ArgumentFormatter.FormatArgumentValue(value, parameterType);
        return SymbolEqualityComparer.Default.Equals(value.Type, parameterType) ? literal : $"({type})({literal})";
    }
}
