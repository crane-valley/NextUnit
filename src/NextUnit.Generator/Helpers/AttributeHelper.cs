using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NextUnit.CodeAnalysis.Shared;
using NextUnit.Generator.Models;

namespace NextUnit.Generator.Helpers;

internal static class AttributeHelper
{
    public const string ITestOutputTypeName =
        NextUnitAttributeNames.GlobalPrefix + NextUnitAttributeNames.ITestOutput;

    public const string ITestContextTypeName =
        NextUnitAttributeNames.GlobalPrefix + NextUnitAttributeNames.ITestContext;

    // Keyword identifiers are escaped, because this text is parsed as C#.
    public static readonly SymbolDisplayFormat FullyQualifiedTypeFormat =
        new(globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
            genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
            miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes |
                                   SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier |
                                   SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

    // typeof and new reject nullable reference annotations.
    public static readonly SymbolDisplayFormat TypeExpressionFormat =
        new(globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
            genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
            miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes |
                                   SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

    // Keyword identifiers stay unescaped, because filters match IDs as plain text.
    public static readonly SymbolDisplayFormat TestIdTypeFormat =
        new(globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
            genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
            miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes |
                                   SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    public static bool IsAttribute(AttributeData attribute, string fullName)
    {
        // Most checks examine an unrelated attribute, so only plausible matches pay for a formatted name.
        return attribute.AttributeClass is { } type &&
            fullName.EndsWith(type.Name, StringComparison.Ordinal) &&
            type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == NextUnitAttributeNames.GlobalPrefix + fullName;
    }

    public static string CreateTestId(IMethodSymbol methodSymbol)
    {
        var typeName = methodSymbol.ContainingType.ToDisplayString(TestIdTypeFormat);
        return $"{typeName}.{methodSymbol.Name}";
    }

    public static string GetFullyQualifiedTypeName(INamedTypeSymbol typeSymbol)
    {
        return typeSymbol.ToDisplayString(FullyQualifiedTypeFormat);
    }

    public static string ToLiteral(string value)
    {
        return SymbolDisplay.FormatLiteral(value, true);
    }

    public static DependencyMetadata GetDependencyMetadata(IMethodSymbol methodSymbol)
    {
        var dependencies = ImmutableArray.CreateBuilder<string>();
        var dependencyInfos = ImmutableArray.CreateBuilder<DependencyDescriptor>();
        var containingType = methodSymbol.ContainingType;
        var typeName = containingType.ToDisplayString(TestIdTypeFormat);

        void AddDependency(string name, bool proceedOnFailure)
        {
            var dependencyId = name.Contains('.') ? name : $"{typeName}.{name}";
            dependencies.Add(dependencyId);
            dependencyInfos.Add(new DependencyDescriptor(dependencyId, proceedOnFailure));
        }

        foreach (var attribute in methodSymbol.GetAttributes())
        {
            if (!IsAttribute(attribute, NextUnitAttributeNames.DependsOn))
            {
                continue;
            }

            if (attribute.ConstructorArguments.Length == 0)
            {
                continue;
            }

            var proceedOnFailure = attribute.NamedArguments
                .Where(arg => arg.Key == "ProceedOnFailure" && arg.Value.Value is bool)
                .Select(arg => (bool)arg.Value.Value!)
                .FirstOrDefault();

            var argument = attribute.ConstructorArguments[0];

            if (argument.Kind == TypedConstantKind.Array && !argument.Values.IsDefault)
            {
                foreach (var value in argument.Values)
                {
                    if (value.Value is string name && !string.IsNullOrWhiteSpace(name))
                    {
                        AddDependency(name, proceedOnFailure);
                    }
                }
            }
            else if (argument.Kind == TypedConstantKind.Primitive && argument.Value is string singleName && !string.IsNullOrWhiteSpace(singleName))
            {
                AddDependency(singleName, proceedOnFailure);
            }
        }

        return new DependencyMetadata(dependencies.ToImmutable(), dependencyInfos.ToImmutable());
    }

    public static (bool isSkipped, string? skipReason) GetSkipInfo(IMethodSymbol methodSymbol)
    {
        foreach (var attribute in methodSymbol.GetAttributes())
        {
            if (!IsAttribute(attribute, NextUnitAttributeNames.Skip))
            {
                continue;
            }

            if (attribute.ConstructorArguments.Length == 0)
            {
                return (true, null);
            }

            var reasonArg = attribute.ConstructorArguments[0];
            if (reasonArg.Value is string reason)
            {
                return (true, reason);
            }

            return (true, null);
        }

        return (false, null);
    }

    public static (bool isExplicit, string? explicitReason) GetExplicitInfo(TestAttributeSources sources)
    {
        foreach (var level in sources.Levels)
        {
            var result = GetExplicitFromSymbol(level);
            if (result.isExplicit)
            {
                return result;
            }
        }

        return (false, null);
    }

    private static (bool isExplicit, string? explicitReason) GetExplicitFromSymbol(ISymbol symbol)
    {
        var explicitAttribute = symbol.GetAttributes()
            .FirstOrDefault(attr => IsAttribute(attr, NextUnitAttributeNames.Explicit));

        if (explicitAttribute is null)
        {
            return (false, null);
        }

        if (explicitAttribute.ConstructorArguments.Length > 0 &&
            explicitAttribute.ConstructorArguments[0].Value is string reason)
        {
            return (true, reason);
        }

        return (true, null);
    }

    public static EquatableArray<string> GetCategories(TestAttributeSources sources) =>
        CollectStrings(sources, NextUnitAttributeNames.Category);

    public static EquatableArray<string> GetTags(TestAttributeSources sources) =>
        CollectStrings(sources, NextUnitAttributeNames.Tag);

    private static EquatableArray<string> CollectStrings(
        TestAttributeSources sources,
        string attributeName)
    {
        var builder = ImmutableArray.CreateBuilder<string>();

        foreach (var level in sources.Levels)
        {
            foreach (var attribute in level.GetAttributes())
            {
                if (!IsAttribute(attribute, attributeName))
                {
                    continue;
                }

                if (attribute.ConstructorArguments.Length > 0 &&
                    attribute.ConstructorArguments[0].Value is string value &&
                    !string.IsNullOrWhiteSpace(value))
                {
                    builder.Add(value);
                }
            }
        }

        return builder.ToImmutable();
    }

    public static int? GetParallelLimit(TestAttributeSources sources)
    {
        foreach (var level in sources.WithAssembly)
        {
            var limit = GetParallelLimitFromSymbol(level);
            if (limit.HasValue)
            {
                return limit;
            }
        }

        return null;
    }

    private static int? GetParallelLimitFromSymbol(ISymbol symbol)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            if (!IsAttribute(attribute, NextUnitAttributeNames.ParallelLimit))
            {
                continue;
            }

            if (attribute.ConstructorArguments.Length == 0)
            {
                continue;
            }

            var value = attribute.ConstructorArguments[0].Value;

            // Only a suppressed NU0019 gets here. A value of 0 or below -1 would abort the whole run.
            if (value is int limit && limit > 0)
            {
                return limit;
            }
        }

        return null;
    }

    public static (bool notInParallel, EquatableArray<string> constraintKeys) GetNotInParallelInfo(TestAttributeSources sources)
    {
        foreach (var level in sources.Levels)
        {
            var info = GetNotInParallelFromSymbol(level);
            if (info.HasValue)
            {
                return (true, info.Value);
            }
        }

        return (false, ImmutableArray<string>.Empty);
    }

    private static ImmutableArray<string>? GetNotInParallelFromSymbol(ISymbol symbol)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            if (!IsAttribute(attribute, NextUnitAttributeNames.NotInParallel))
            {
                continue;
            }

            if (attribute.ConstructorArguments.Length == 0)
            {
                return ImmutableArray<string>.Empty;
            }

            var argument = attribute.ConstructorArguments[0];
            if (argument.IsNull)
            {
                return ImmutableArray<string>.Empty;
            }
            if (argument.Kind == TypedConstantKind.Array && !argument.Values.IsDefault)
            {
                var builder = ImmutableArray.CreateBuilder<string>();
                foreach (var value in argument.Values)
                {
                    if (value.Value is string key && !string.IsNullOrWhiteSpace(key))
                    {
                        builder.Add(key);
                    }
                }
                return builder.ToImmutable();
            }
        }

        return null;
    }

    public static string? GetParallelGroup(TestAttributeSources sources)
    {
        foreach (var level in sources.Levels)
        {
            var group = GetParallelGroupFromSymbol(level);
            if (group is not null)
            {
                return group;
            }
        }

        return null;
    }

    private static string? GetParallelGroupFromSymbol(ISymbol symbol)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            if (!IsAttribute(attribute, NextUnitAttributeNames.ParallelGroup))
            {
                continue;
            }

            if (attribute.ConstructorArguments.Length > 0 &&
                attribute.ConstructorArguments[0].Value is string groupName &&
                !string.IsNullOrWhiteSpace(groupName))
            {
                return groupName;
            }
        }

        return null;
    }

    public static EquatableArray<int> GetLifecycleScopes(IMethodSymbol methodSymbol, string attributeMetadataName)
    {
        var builder = ImmutableArray.CreateBuilder<int>();

        foreach (var attribute in methodSymbol.GetAttributes())
        {
            if (!IsAttribute(attribute, attributeMetadataName))
            {
                continue;
            }

            if (attribute.ConstructorArguments.Length == 0)
            {
                continue;
            }

            var value = attribute.ConstructorArguments[0].Value;

            if (value is int scope)
            {
                builder.Add(scope);
            }
        }

        return builder.ToImmutable();
    }

    public static int? GetTimeout(TestAttributeSources sources)
    {
        foreach (var level in sources.WithAssembly)
        {
            var timeout = GetTimeoutFromSymbol(level);
            if (timeout.HasValue)
            {
                return timeout;
            }
        }

        return null;
    }

    private static int? GetTimeoutFromSymbol(ISymbol symbol)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            if (!IsAttribute(attribute, NextUnitAttributeNames.Timeout))
            {
                continue;
            }

            if (attribute.ConstructorArguments.Length == 0)
            {
                continue;
            }

            if (attribute.ConstructorArguments[0].Value is int timeout && timeout > 0)
            {
                return timeout;
            }
        }

        return null;
    }

    public static (string? CultureName, string? UICultureName) GetCultureNames(
        TestAttributeSources sources)
    {
        string? cultureName = null;
        string? uiCultureName = null;

        foreach (var symbol in sources.WithAssembly)
        {
            var isInvariant = HasAttribute(symbol, NextUnitAttributeNames.InvariantCulture);

            cultureName ??= GetCultureNameFromSymbol(symbol, NextUnitAttributeNames.Culture)
                ?? (isInvariant ? "" : null);
            uiCultureName ??= GetCultureNameFromSymbol(symbol, NextUnitAttributeNames.UICulture)
                ?? (isInvariant ? "" : null);

            if (cultureName is not null && uiCultureName is not null)
            {
                break;
            }
        }

        return (cultureName, uiCultureName);
    }

    private static string? GetCultureNameFromSymbol(ISymbol symbol, string attributeName)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            if (!IsAttribute(attribute, attributeName))
            {
                continue;
            }

            if (attribute.ConstructorArguments.Length == 0)
            {
                continue;
            }

            // The generated path never constructs the attribute, so its ArgumentNullException never runs.
            if (attribute.ConstructorArguments[0].Value is string name)
            {
                return name;
            }
        }

        return null;
    }

    private static bool HasAttribute(ISymbol symbol, string attributeName)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            if (IsAttribute(attribute, attributeName))
            {
                return true;
            }
        }

        return false;
    }

    public static int GetExecutionPriority(TestAttributeSources sources)
    {
        foreach (var level in sources.Levels)
        {
            var priority = GetExecutionPriorityFromSymbol(level);
            if (priority.HasValue)
            {
                return priority.Value;
            }
        }

        return 0;
    }

    private static int? GetExecutionPriorityFromSymbol(ISymbol symbol)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            if (!IsAttribute(attribute, NextUnitAttributeNames.ExecutionPriority))
            {
                continue;
            }

            if (attribute.ConstructorArguments.Length == 0)
            {
                continue;
            }

            if (attribute.ConstructorArguments[0].Value is int priority)
            {
                return priority;
            }
        }

        return null;
    }

    // Taken whole from one level: a method that restates the count must not inherit another policy.
    public static (int? retryCount, int retryDelayMs, string? retryPolicyTypeName, bool isFlaky, string? flakyReason) GetRetryInfo(
        TestAttributeSources sources,
        SemanticModel? semanticModel)
    {
        var retry = default(RetryDeclaration);
        var retryIsInherited = false;
        var isFlaky = false;
        string? flakyReason = null;

        foreach (var level in sources.Levels)
        {
            if (!retry.Count.HasValue)
            {
                retry = GetRetryFromSymbol(level);
                if (retry.Count.HasValue)
                {
                    retryIsInherited = !sources.IsDeclaredHere(level);
                }
            }

            var (levelIsFlaky, levelReason) = GetFlakyFromSymbol(level);
            isFlaky |= levelIsFlaky;
            flakyReason ??= levelReason;
        }

        // Dropped only where the non-configurable NEXTUNIT016 reports it. NU0016 can be suppressed, and dropping
        // the policy then would silently switch the test to default retries.
        var policyTypeName = FormatPolicyType(retry.PolicyType);
        if (retryIsInherited &&
            retry.PolicyType is not null &&
            !CanEmitType(retry.PolicyType, policyTypeName, semanticModel))
        {
            policyTypeName = null;
        }

        return (retry.Count, retry.DelayMs, policyTypeName, isFlaky, flakyReason);
    }

    public static string? GetUnreachableEmittedTypeName(
        TestAttributeSources sources,
        SemanticModel? semanticModel)
    {
        var formatterType = ResolveDisplayNameFormatterType(sources);
        if (formatterType is not null &&
            !CanEmitType(formatterType, formatterType.ToDisplayString(FullyQualifiedTypeFormat), semanticModel))
        {
            return formatterType.ToDisplayString(FullyQualifiedTypeFormat);
        }

        var policyType = ResolveInheritedRetryPolicyType(sources);
        if (policyType is not null &&
            !CanEmitType(policyType, FormatPolicyType(policyType), semanticModel))
        {
            return policyType.ToDisplayString(FullyQualifiedTypeFormat);
        }

        return null;
    }

    // A public type can still be unwritable: an extern alias hides it from a global::-rooted name.
    private static bool CanEmitType(ITypeSymbol type, string? typeExpression, SemanticModel? semanticModel) =>
        GeneratedRegistryAccess.CanReachType(type, semanticModel?.Compilation.Assembly) &&
        (typeExpression is null || GeneratedRegistryAccess.NameBindsToType(typeExpression, type, semanticModel));

    private static ITypeSymbol? ResolveInheritedRetryPolicyType(
        TestAttributeSources sources)
    {
        foreach (var level in sources.Levels)
        {
            var declaration = GetRetryFromSymbol(level);
            if (!declaration.Count.HasValue)
            {
                continue;
            }

            return sources.IsDeclaredHere(level) ? null : declaration.PolicyType;
        }

        return null;
    }

    public static int? GetRepeatCount(IMethodSymbol methodSymbol)
    {
        foreach (var attribute in methodSymbol.GetAttributes())
        {
            if (!IsAttribute(attribute, NextUnitAttributeNames.Repeat))
            {
                continue;
            }

            if (attribute.ConstructorArguments.Length == 0)
            {
                continue;
            }

            if (attribute.ConstructorArguments[0].Value is int count && count > 0)
            {
                return count;
            }
        }

        return null;
    }

    public static EquatableArray<ParameterDescriptor> GetParameters(IMethodSymbol methodSymbol)
    {
        if (methodSymbol.Parameters.Length == 0)
        {
            return EquatableArray<ParameterDescriptor>.Empty;
        }

        var builder = ImmutableArray.CreateBuilder<ParameterDescriptor>(methodSymbol.Parameters.Length);

        foreach (var parameter in methodSymbol.Parameters)
        {
            builder.Add(new ParameterDescriptor(
                parameter.Name,
                // A dynamic argument would defer overload selection to the runtime binder.
                parameter.Type.TypeKind == TypeKind.Dynamic ? "object" : parameter.Type.ToDisplayString(TypeExpressionFormat),
                parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                parameter.Type.IsValueType));
        }

        return new EquatableArray<ParameterDescriptor>(builder.ToImmutable());
    }

    public static TestClassConstructorMetadata GetTestClassConstructorMetadata(INamedTypeSymbol typeSymbol)
    {
        if (typeSymbol.IsAbstract)
        {
            return new TestClassConstructorMetadata(
                TestClassConstructorKind.Uninstantiable,
                requiresTestOutput: false,
                requiresTestContext: false);
        }

        var hasParameterless = false;
        var hasContext = false;
        var hasOutput = false;
        var requiresTestContext = false;
        var requiresTestOutput = false;
        TestClassConstructorKind? twoParameterKind = null;

        foreach (var constructor in typeSymbol.InstanceConstructors)
        {
            if (constructor.DeclaredAccessibility != Accessibility.Public)
            {
                continue;
            }

            var parameters = constructor.Parameters;
            foreach (var parameter in parameters)
            {
                var parameterType = parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                requiresTestContext |= parameterType == ITestContextTypeName;
                requiresTestOutput |= parameterType == ITestOutputTypeName;
            }

            if (parameters.Length == 0)
            {
                hasParameterless = true;
                continue;
            }

            if (parameters.Length == 1)
            {
                var parameterType = parameters[0].Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                hasContext |= parameterType == ITestContextTypeName;
                hasOutput |= parameterType == ITestOutputTypeName;
                continue;
            }

            if (parameters.Length == 2)
            {
                var first = parameters[0].Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                var second = parameters[1].Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                if (twoParameterKind is null &&
                    first == ITestContextTypeName &&
                    second == ITestOutputTypeName)
                {
                    twoParameterKind = TestClassConstructorKind.ContextAndOutput;
                }

                if (twoParameterKind is null &&
                    first == ITestOutputTypeName &&
                    second == ITestContextTypeName)
                {
                    twoParameterKind = TestClassConstructorKind.OutputAndContext;
                }
            }
        }

        var kind = twoParameterKind ??
            (hasContext
                ? TestClassConstructorKind.Context
                : hasOutput
                    ? TestClassConstructorKind.Output
                    : hasParameterless
                        ? TestClassConstructorKind.Parameterless
                        : TestClassConstructorKind.None);

        return new TestClassConstructorMetadata(kind, requiresTestOutput, requiresTestContext);
    }

    // NU0015 can be suppressed, so more than one retry attribute still needs a fixed answer.
    private static RetryDeclaration GetRetryFromSymbol(ISymbol symbol)
    {
        RetryDeclaration? plain = null;

        foreach (var attribute in symbol.GetAttributes())
        {
            var policyType = RetryAttributeMatcher.GetPolicyType(attribute);
            var isRetry = policyType is not null || RetryAttributeMatcher.IsPlainRetry(attribute);
            if (!isRetry || attribute.ConstructorArguments.Length == 0)
            {
                continue;
            }

            var count = attribute.ConstructorArguments[0].Value as int? ?? 1;
            var delayMs = attribute.ConstructorArguments.Length >= 2
                ? attribute.ConstructorArguments[1].Value as int? ?? 0
                : 0;

            if (policyType is not null)
            {
                return new RetryDeclaration(count, delayMs, policyType);
            }

            plain ??= new RetryDeclaration(count, delayMs, policyType: null);
        }

        return plain ?? new RetryDeclaration(count: null, delayMs: 0, policyType: null);
    }

    // new global::Policy?() is not valid C#, and [Retry<Policy?>(2)] is only a nullability warning.
    private static string? FormatPolicyType(ITypeSymbol? policyType) =>
        policyType?.ToDisplayString(TypeExpressionFormat);

    // netstandard2.0 has no IsExternalInit, so this cannot be a record.
    private readonly struct RetryDeclaration
    {
        public RetryDeclaration(int? count, int delayMs, ITypeSymbol? policyType)
        {
            Count = count;
            DelayMs = delayMs;
            PolicyType = policyType;
        }

        public int? Count { get; }
        public int DelayMs { get; }
        public ITypeSymbol? PolicyType { get; }
    }

    private static (bool isFlaky, string? reason) GetFlakyFromSymbol(ISymbol symbol)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            if (!IsAttribute(attribute, NextUnitAttributeNames.Flaky))
            {
                continue;
            }

            var reason = attribute.ConstructorArguments.Length > 0
                ? attribute.ConstructorArguments[0].Value as string
                : null;

            return (true, reason);
        }

        return (false, null);
    }

    public static string? GetCustomDisplayName(IMethodSymbol methodSymbol)
    {
        foreach (var attribute in methodSymbol.GetAttributes())
        {
            if (!IsAttribute(attribute, NextUnitAttributeNames.DisplayName))
            {
                continue;
            }

            if (attribute.ConstructorArguments.Length > 0 &&
                attribute.ConstructorArguments[0].Value is string displayName)
            {
                return displayName;
            }
        }

        return null;
    }

    public static string? GetDisplayNameFormatterType(
        TestAttributeSources sources,
        SemanticModel? semanticModel)
    {
        var formatterType = ResolveDisplayNameFormatterType(sources);
        if (formatterType is null)
        {
            return null;
        }

        var typeName = formatterType.ToDisplayString(FullyQualifiedTypeFormat);
        return CanEmitType(formatterType, typeName, semanticModel) ? typeName : null;
    }

    private static ITypeSymbol? ResolveDisplayNameFormatterType(
        TestAttributeSources sources)
    {
        // DisplayNameBuilder applies a formatter ahead of the template, so an inherited formatter would
        // discard the name that the method asked for.
        var namesItself = GetCustomDisplayName(sources.Method) is not null;

        foreach (var level in sources.Levels)
        {
            if (namesItself && !SymbolEqualityComparer.Default.Equals(level, sources.Method))
            {
                return null;
            }

            if (GetDisplayNameFormatterFromSymbol(level) is { } formatter)
            {
                return formatter;
            }
        }

        return null;
    }

    private static ITypeSymbol? GetDisplayNameFormatterFromSymbol(ISymbol symbol)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            if (IsAttribute(attribute, NextUnitAttributeNames.DisplayNameFormatter) &&
                attribute.ConstructorArguments.Length > 0 &&
                attribute.ConstructorArguments[0].Value is INamedTypeSymbol formatterType)
            {
                return formatterType;
            }

            var attrClass = attribute.AttributeClass;
            if (attrClass is { IsGenericType: true })
            {
                var constructedFrom = attrClass.ConstructedFrom;

                // The constructed display string carries the type argument, so it never equals a stored name.
                if (constructedFrom is
                    {
                        MetadataName: "DisplayNameFormatterAttribute`1",
                        ContainingType: null,
                        ContainingNamespace: { Name: NextUnitAttributeNames.Namespace, ContainingNamespace.IsGlobalNamespace: true }
                    })
                {
                    return attrClass.TypeArguments[0];
                }
            }
        }

        return null;
    }

}
