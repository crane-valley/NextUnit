using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using NextUnit.CodeAnalysis.Shared;
using NextUnit.Generator.Models;

namespace NextUnit.Generator.Helpers;

internal static class LifecycleMethodFactory
{
    // FullyQualifiedFormat prints a method as its bare name, so every hook called Setup would share a key.
    private static readonly SymbolDisplayFormat _overrideRootFormat =
        new(globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
            genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
            memberOptions: SymbolDisplayMemberOptions.IncludeContainingType |
                SymbolDisplayMemberOptions.IncludeParameters |
                SymbolDisplayMemberOptions.IncludeExplicitInterface,
            parameterOptions: SymbolDisplayParameterOptions.IncludeType |
                SymbolDisplayParameterOptions.IncludeParamsRefOut,
            miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    public static LifecycleMethodDescriptor? TryCreate(
        IMethodSymbol methodSymbol,
        string invocationTypeName,
        KnownReturnTypes knownTypes,
        SemanticModel? semanticModel,
        bool isBefore)
    {
        var scopes = AttributeHelper.GetLifecycleScopes(
            methodSymbol,
            isBefore ? NextUnitAttributeNames.Before : NextUnitAttributeNames.After);

        if (scopes.IsDefaultOrEmpty)
        {
            return null;
        }

        return new LifecycleMethodDescriptor(
            AttributeHelper.GetFullyQualifiedTypeName(methodSymbol.ContainingType.OriginalDefinition),
            invocationTypeName,
            methodSymbol.Name,
            GetOverrideRootId(methodSymbol),
            IsReachableFrom(methodSymbol, invocationTypeName, semanticModel),
            methodSymbol.MethodKind == MethodKind.ExplicitInterfaceImplementation,
            isBefore ? scopes : EquatableArray<int>.Empty,
            isBefore ? EquatableArray<int>.Empty : scopes,
            methodSymbol.IsStatic,
            GetReturnKind(methodSymbol, knownTypes),
            HasTrailingCancellationToken(methodSymbol));
    }

    // A generator also runs on half-typed code, so error types and cycles end the walk.
    public static EquatableArray<LifecycleMethodDescriptor> CollectInherited(
        INamedTypeSymbol typeSymbol,
        KnownReturnTypes knownTypes,
        SemanticModel? semanticModel)
    {
        if (typeSymbol.BaseType is null or { SpecialType: SpecialType.System_Object })
        {
            return EquatableArray<LifecycleMethodDescriptor>.Empty;
        }

        var levels = new List<ImmutableArray<LifecycleMethodDescriptor>>();

        var visited = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);

        for (var baseType = typeSymbol.BaseType;
             baseType is not null &&
                 baseType.SpecialType != SpecialType.System_Object &&
                 baseType.TypeKind != TypeKind.Error &&
                 visited.Add(baseType);
             baseType = baseType.BaseType)
        {
            levels.Add(CollectDeclared(baseType, knownTypes, semanticModel));
        }

        if (levels.Count == 0)
        {
            return EquatableArray<LifecycleMethodDescriptor>.Empty;
        }

        var builder = ImmutableArray.CreateBuilder<LifecycleMethodDescriptor>();

        for (var i = levels.Count - 1; i >= 0; i--)
        {
            builder.AddRange(levels[i]);
        }

        return new EquatableArray<LifecycleMethodDescriptor>(builder.ToImmutable());
    }

    private static ImmutableArray<LifecycleMethodDescriptor> CollectDeclared(
        INamedTypeSymbol type,
        KnownReturnTypes knownTypes,
        SemanticModel? semanticModel)
    {
        var invocationTypeName = AttributeHelper.GetFullyQualifiedTypeName(type);
        var builder = ImmutableArray.CreateBuilder<LifecycleMethodDescriptor>();

        foreach (var member in type.GetMembers())
        {
            // Collected although the registry can never call one, so that NEXTUNIT017 can name it.
            if (member is not IMethodSymbol
                {
                    MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation
                } method)
            {
                continue;
            }

            var before = TryCreate(method, invocationTypeName, knownTypes, semanticModel, isBefore: true);
            if (before is not null)
            {
                builder.Add(before);
            }

            var after = TryCreate(method, invocationTypeName, knownTypes, semanticModel, isBefore: false);
            if (after is not null)
            {
                builder.Add(after);
            }
        }

        return builder.ToImmutable();
    }

    // A public type can still be unwritable: an extern alias hides it from a global::-rooted name.
    private static bool IsReachableFrom(
        IMethodSymbol methodSymbol,
        string invocationTypeName,
        SemanticModel? semanticModel) =>
        GeneratedRegistryAccess.CanReachMember(methodSymbol, semanticModel?.Compilation.Assembly) &&
        GeneratedRegistryAccess.NameBindsToType(invocationTypeName, methodSymbol.ContainingType, semanticModel);

    private static string GetOverrideRootId(IMethodSymbol methodSymbol)
    {
        var root = methodSymbol;
        var visited = new HashSet<ISymbol>(SymbolEqualityComparer.Default) { root };

        while (root.OverriddenMethod is { } overridden && visited.Add(overridden))
        {
            root = overridden;
        }

        return root.OriginalDefinition.ToDisplayString(_overrideRootFormat);
    }

    private static MethodReturnKind GetReturnKind(IMethodSymbol methodSymbol, KnownReturnTypes knownTypes)
    {
        // The shared classifier reports async void as Void because AsyncVoidTestAnalyzer covers it, but
        // no awaitable delegate can be emitted for it.
        if (methodSymbol.IsAsync && methodSymbol.ReturnsVoid)
        {
            return MethodReturnKind.Unsupported;
        }

        return knownTypes.Classify(methodSymbol);
    }

    private static bool HasTrailingCancellationToken(IMethodSymbol methodSymbol)
    {
        var parameters = methodSymbol.Parameters;
        return parameters.Length > 0 &&
            WellKnownTypeNames.IsCancellationToken(parameters[parameters.Length - 1].Type);
    }
}
