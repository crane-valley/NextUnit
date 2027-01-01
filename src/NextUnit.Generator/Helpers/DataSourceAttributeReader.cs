using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using NextUnit.CodeAnalysis.Shared;
using NextUnit.Generator.Models;

namespace NextUnit.Generator.Helpers;

internal static class DataSourceAttributeReader
{
    public static (EquatableArray<ArgumentSet> Rows, KeyedDataSignature Signature) GetArgumentSets(
        IMethodSymbol methodSymbol)
    {
        var builder = ImmutableArray.CreateBuilder<ArgumentSet>();
        var signature = KeyedDataSignature.NotUsed;

        foreach (var attribute in methodSymbol.GetAttributes())
        {
            if (NextUnitAttributeNames.MatchesNonGeneric(attribute, NextUnitAttributeNames.SimpleNames.Arguments))
            {
                if (attribute.ConstructorArguments.Length == 1
                    && attribute.ConstructorArguments[0] is { Kind: TypedConstantKind.Array } arguments)
                {
                    builder.Add(new ArgumentSet(ConstantValueFactory.CreateRange(
                        arguments.IsNull ? attribute.ConstructorArguments : arguments.Values)));
                }
            }
            else if (NextUnitAttributeNames.MatchesNonGeneric(attribute, NextUnitAttributeNames.SimpleNames.KeyedData))
            {
                if (signature == KeyedDataSignature.NotUsed)
                {
                    signature = IsKeyedSignature(methodSymbol.Parameters) ? KeyedDataSignature.Valid : KeyedDataSignature.Invalid;
                }

                var key = attribute.ConstructorArguments.Length == 1
                    && attribute.ConstructorArguments[0] is { Kind: TypedConstantKind.Primitive, Value: string value }
                    ? value
                    : string.Empty;
                builder.Add(new ArgumentSet(ConstantValueFactory.CreateRange(attribute.ConstructorArguments), key));
            }
        }

        return (builder.ToImmutable(), signature);
    }

    private static bool IsKeyedSignature(ImmutableArray<IParameterSymbol> parameters) =>
        parameters.Length is 1 or 2
        && parameters[0] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_String }
        && (parameters.Length == 1 || (parameters[1].RefKind == RefKind.None
            && WellKnownTypeNames.IsCancellationToken(parameters[1].Type)));

    public static EquatableArray<TestDataSource> GetTestDataSources(
        IMethodSymbol methodSymbol,
        KnownDataSourceTypes knownDataSourceTypes,
        ref string? unreachableType)
    {
        var builder = ImmutableArray.CreateBuilder<TestDataSource>();

        foreach (var attribute in methodSymbol.GetAttributes())
        {
            if (!AttributeHelper.IsAttribute(attribute, NextUnitAttributeNames.TestData))
            {
                continue;
            }

            if (attribute.ConstructorArguments.Length == 0)
            {
                continue;
            }

            if (attribute.ConstructorArguments[0].Value is not string memberName ||
                string.IsNullOrEmpty(memberName))
            {
                continue;
            }

            var memberTypeArg = attribute.NamedArguments
                .Where(arg => arg.Key == "MemberType" && arg.Value.Value is INamedTypeSymbol)
                .Select(arg => (INamedTypeSymbol)arg.Value.Value!)
                .FirstOrDefault();

            var memberType = memberTypeArg ?? methodSymbol.ContainingType;
            var (memberTypeName, unreachableMemberTypeName) = GetEmittableTypeName(
                memberTypeArg,
                knownDataSourceTypes,
                AttributeHelper.FullyQualifiedTypeFormat);

            var deferredEnumeration = attribute.NamedArguments
                .Any(arg => arg.Key == "DeferredEnumeration" && arg.Value.Value is true);

            var binding = DataSourceMemberResolver.Resolve(memberType, memberName, knownDataSourceTypes);
            if (binding.Issue == DataSourceBindingIssue.MemberNotAccessible &&
                KnownDataSourceTypes.IsTestDataReference(knownDataSourceTypes.Classify(binding.MemberType).RowType))
            {
                // NU0020 may be disabled. Reflection cannot select the typed index enumerator.
                unreachableMemberTypeName ??= memberType.ToDisplayString(AttributeHelper.FullyQualifiedTypeFormat);
            }
            var member = ResolveTestDataMember(binding, knownDataSourceTypes, ref unreachableType);

            builder.Add(new TestDataSource(
                memberName: memberName,
                memberTypeName: memberTypeName,
                declaringTypeName: member.DeclaringTypeName,
                memberKind: member.Kind,
                shape: member.Shape,
                rowTypeName: member.RowTypeName,
                acceptsCancellationToken: member.AcceptsCancellationToken,
                deferredEnumeration: deferredEnumeration,
                unreachableMemberTypeName: unreachableMemberTypeName));
        }

        return builder.ToImmutable();
    }

    public static EquatableArray<ClassDataSource> GetClassDataSources(
        IMethodSymbol methodSymbol,
        KnownDataSourceTypes knownDataSourceTypes,
        ref string? unreachableType)
    {
        var builder = ImmutableArray.CreateBuilder<ClassDataSource>();

        foreach (var attribute in methodSymbol.GetAttributes())
        {
            var sourceTypes = ClassDataSourceAttributeMatcher.GetClassDataSourceTypes(attribute);
            if (sourceTypes.IsEmpty)
            {
                continue;
            }

            var sharedType = 0;
            var key = (string?)null;

            foreach (var namedArg in attribute.NamedArguments)
            {
                if (namedArg.Key == "Shared" && namedArg.Value.Value is int sharedValue)
                {
                    sharedType = sharedValue;
                }
                else if (namedArg.Key == "Key" && namedArg.Value.Value is string keyValue)
                {
                    key = keyValue;
                }
            }

            foreach (var typeArg in sourceTypes)
            {
                var typeName = typeArg.ToDisplayString(AttributeHelper.TypeExpressionFormat);

                var classification = knownDataSourceTypes.Classify(typeArg);
                var rowTypeName = GetRowTypeName(classification, knownDataSourceTypes, ref unreachableType);

                builder.Add(new ClassDataSource(typeName, typeArg.MetadataName, sharedType, key, rowTypeName));
            }
        }

        return builder.ToImmutable();
    }

    public static EquatableArray<MatrixParameterDescriptor> GetMatrixParameters(IMethodSymbol methodSymbol)
    {
        var builder = ImmutableArray.CreateBuilder<MatrixParameterDescriptor>();

        for (var i = 0; i < methodSymbol.Parameters.Length; i++)
        {
            var parameter = methodSymbol.Parameters[i];

            foreach (var attribute in parameter.GetAttributes())
            {
                if (!AttributeHelper.IsAttribute(attribute, NextUnitAttributeNames.Matrix))
                {
                    continue;
                }

                if (attribute.ConstructorArguments.Length == 0)
                {
                    continue;
                }

                var valuesArg = attribute.ConstructorArguments[0];
                if (valuesArg.Kind == TypedConstantKind.Array)
                {
                    builder.Add(new MatrixParameterDescriptor(i, parameter.Name, ConstantValueFactory.CreateRange(valuesArg.Values)));
                }
            }
        }

        return builder.ToImmutable();
    }

    public static EquatableArray<MatrixExclusionDescriptor> GetMatrixExclusions(IMethodSymbol methodSymbol)
    {
        var builder = ImmutableArray.CreateBuilder<MatrixExclusionDescriptor>();

        foreach (var attribute in methodSymbol.GetAttributes())
        {
            if (!AttributeHelper.IsAttribute(attribute, NextUnitAttributeNames.MatrixExclusion))
            {
                continue;
            }

            if (attribute.ConstructorArguments.Length == 0)
            {
                continue;
            }

            var valuesArg = attribute.ConstructorArguments[0];
            if (valuesArg.Kind == TypedConstantKind.Array)
            {
                builder.Add(new MatrixExclusionDescriptor(ConstantValueFactory.CreateRange(valuesArg.Values)));
            }
        }

        return builder.ToImmutable();
    }

    public static EquatableArray<ParameterDataSourceDescriptor> GetCombinedParameterSources(
        IMethodSymbol methodSymbol,
        KnownDataSourceTypes knownDataSourceTypes)
    {
        var builder = ImmutableArray.CreateBuilder<ParameterDataSourceDescriptor>();
        var hasAnySource = false;

        for (var i = 0; i < methodSymbol.Parameters.Length; i++)
        {
            var parameter = methodSymbol.Parameters[i];
            var descriptor = TryGetParameterDataSource(parameter, i, knownDataSourceTypes);

            if (descriptor is not null)
            {
                hasAnySource = true;
                builder.Add(descriptor);
            }
        }

        return hasAnySource
            ? new EquatableArray<ParameterDataSourceDescriptor>(builder.ToImmutable())
            : EquatableArray<ParameterDataSourceDescriptor>.Empty;
    }

    private static ParameterDataSourceDescriptor? TryGetParameterDataSource(
        IParameterSymbol parameter,
        int index,
        KnownDataSourceTypes knownDataSourceTypes)
    {
        var selected = ParameterDataSourceSelector.Select(parameter);
        if (selected.Attribute is not { } attribute)
        {
            return null;
        }

        switch (selected.Kind)
        {
            case ParameterDataSourceAttributeKind.Values:
                return new ParameterDataSourceDescriptor(
                    parameterIndex: index,
                    parameterName: parameter.Name,
                    kind: ParameterDataSourceKind.Inline,
                    inlineValues: ConstantValueFactory.CreateRange(attribute.ConstructorArguments[0].Values),
                    memberName: null,
                    memberTypeName: null,
                    declaringTypeName: null,
                    memberKind: DataSourceMemberKind.Unknown,
                    classTypeName: null,
                    sharedType: 0,
                    sharedKey: null);

            case ParameterDataSourceAttributeKind.ValuesFromMember
                when attribute.ConstructorArguments[0].Value is string memberName:
            {
                var memberTypeArg = attribute.NamedArguments
                    .Where(arg => arg.Key == "MemberType")
                    .Select(arg => arg.Value.Value as INamedTypeSymbol)
                    .FirstOrDefault(t => t is not null);

                var memberType = memberTypeArg ?? parameter.ContainingSymbol.ContainingType;
                var (memberTypeName, unreachableMemberTypeName) = GetEmittableTypeName(
                    memberTypeArg,
                    knownDataSourceTypes,
                    AttributeHelper.TypeExpressionFormat);
                var (memberKind, declaringTypeName) = GetDataSourceMemberKind(
                    memberType,
                    memberName,
                    knownDataSourceTypes);

                return new ParameterDataSourceDescriptor(
                    parameterIndex: index,
                    parameterName: parameter.Name,
                    kind: ParameterDataSourceKind.Member,
                    inlineValues: EquatableArray<ConstantValue>.Empty,
                    memberName: memberName,
                    memberTypeName: memberTypeName,
                    declaringTypeName: declaringTypeName,
                    memberKind: memberKind,
                    classTypeName: null,
                    sharedType: 0,
                    sharedKey: null,
                    unreachableMemberTypeName: unreachableMemberTypeName);
            }

            case ParameterDataSourceAttributeKind.ValuesFrom
                when ClassDataSourceAttributeMatcher.GetValuesFromType(attribute) is { } typeArg:
            {
                var classTypeName = typeArg.ToDisplayString(AttributeHelper.TypeExpressionFormat);
                var sharedType = 0;
                var key = (string?)null;

                foreach (var namedArg in attribute.NamedArguments)
                {
                    if (namedArg.Key == "Shared" && namedArg.Value.Value is int sharedValue)
                    {
                        sharedType = sharedValue;
                    }
                    else if (namedArg.Key == "Key" && namedArg.Value.Value is string keyValue)
                    {
                        key = keyValue;
                    }
                }

                return new ParameterDataSourceDescriptor(
                    parameterIndex: index,
                    parameterName: parameter.Name,
                    kind: ParameterDataSourceKind.Class,
                    inlineValues: EquatableArray<ConstantValue>.Empty,
                    memberName: null,
                    memberTypeName: null,
                    declaringTypeName: null,
                    memberKind: DataSourceMemberKind.Unknown,
                    classTypeName: classTypeName,
                    sharedType: sharedType,
                    sharedKey: key);
            }

            default:
                return null;
        }
    }

    // The withheld name is returned separately: a source that names no type is read from the test class,
    // which could silently supply the wrong rows.
    private static (string? Emittable, string? Unreachable) GetEmittableTypeName(
        INamedTypeSymbol? memberTypeArg,
        KnownDataSourceTypes knownDataSourceTypes,
        SymbolDisplayFormat format)
    {
        if (memberTypeArg is null)
        {
            return (null, null);
        }

        var name = memberTypeArg.ToDisplayString(format);

        return GeneratedRegistryAccess.CanReachType(memberTypeArg, knownDataSourceTypes.CompilingAssembly)
            ? (name, null)
            : (null, name);
    }

    private static (DataSourceMemberKind Kind, string? DeclaringTypeName) GetDataSourceMemberKind(
        INamedTypeSymbol? typeSymbol,
        string memberName,
        KnownDataSourceTypes knownDataSourceTypes)
    {
        if (typeSymbol is null)
        {
            return (DataSourceMemberKind.Unknown, null);
        }

        foreach (var member in DataSourceMemberResolver.GetCandidateMembers(typeSymbol, memberName))
        {
            if (!member.IsStatic)
            {
                continue;
            }

            // The emitted call has no type argument, so a generic overload cannot be bound.
            var kind = member switch
            {
                IMethodSymbol { Parameters.Length: 0, Arity: 0 } => DataSourceMemberKind.Method,
                IPropertySymbol => DataSourceMemberKind.Property,
                IFieldSymbol => DataSourceMemberKind.Field,
                _ => DataSourceMemberKind.Unknown
            };

            if (kind == DataSourceMemberKind.Unknown)
            {
                continue;
            }

            return GeneratedRegistryAccess.CanReachMember(member, knownDataSourceTypes.CompilingAssembly)
                ? (kind, GetDeclaringTypeName(member, knownDataSourceTypes))
                : (DataSourceMemberKind.Unknown, null);
        }

        return (DataSourceMemberKind.Unknown, null);
    }

    private static (DataSourceMemberKind Kind, string? DeclaringTypeName, DataSourceShape Shape, string? RowTypeName, bool AcceptsCancellationToken) ResolveTestDataMember(
        ResolvedDataSourceMember resolved,
        KnownDataSourceTypes knownDataSourceTypes,
        ref string? unreachableType)
    {
        var kind = resolved.Issue == DataSourceBindingIssue.None
            ? resolved.Symbol switch
            {
                IMethodSymbol => DataSourceMemberKind.Method,
                IPropertySymbol => DataSourceMemberKind.Property,
                IFieldSymbol => DataSourceMemberKind.Field,
                _ => DataSourceMemberKind.Unknown
            }
            : DataSourceMemberKind.Unknown;

        if (kind == DataSourceMemberKind.Unknown)
        {
            return (DataSourceMemberKind.Unknown, null, DataSourceShape.Sync, null, false);
        }

        var classification = knownDataSourceTypes.Classify(resolved.MemberType);

        var rowTypeName = GetRowTypeName(classification, knownDataSourceTypes, ref unreachableType);

        return (
            kind,
            GetDeclaringTypeName(resolved.Symbol, knownDataSourceTypes),
            classification.Shape,
            rowTypeName,
            resolved.AcceptsCancellationToken);
    }

    private static string? GetRowTypeName(
        DataSourceClassification classification,
        KnownDataSourceTypes knownDataSourceTypes,
        ref string? unreachableType)
    {
        // A reference source's non-generic enumerator can read values instead of the index.
        var stream = classification.Shape == DataSourceShape.AsyncEnumerable;
        var reference = KnownDataSourceTypes.IsTestDataReference(classification.RowType);
        if (classification.RowType is not { } rowType ||
            (!classification.RowTypeIsAmbiguous && (stream || !reference)))
        {
            return null;
        }

        var typeExpression = rowType.ToDisplayString(AttributeHelper.TypeExpressionFormat);

        if (stream && !reference)
        {
            return typeExpression;
        }

        // A speculative model returns no diagnostic for CS0619, so an obsolete type needs its own check.
        if (GeneratedRegistryAccess.CanReachType(rowType, knownDataSourceTypes.CompilingAssembly) &&
            GeneratedRegistryAccess.NameBindsToType(typeExpression, rowType, knownDataSourceTypes.SemanticModel) &&
            !GeneratedRegistryAccess.NameSpellsAnErrorObsoleteType(rowType))
        {
            return typeExpression;
        }

        // A reference index needs the typed reader, so NEXTUNIT016 is reported instead of a fallback.
        if (reference)
        {
            unreachableType ??= typeExpression;
        }
        return null;
    }

    private static string? GetDeclaringTypeName(ISymbol? member, KnownDataSourceTypes knownDataSourceTypes)
    {
        if (member?.ContainingType is not { } declaringType)
        {
            return null;
        }

        var typeExpression = declaringType.ToDisplayString(AttributeHelper.TypeExpressionFormat);

        return GeneratedRegistryAccess.NameBindsToType(typeExpression, declaringType, knownDataSourceTypes.SemanticModel) &&
            !GeneratedRegistryAccess.NameSpellsAnErrorObsoleteType(declaringType)
            ? typeExpression
            : null;
    }
}
