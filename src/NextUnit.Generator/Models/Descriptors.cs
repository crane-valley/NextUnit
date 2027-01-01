using NextUnit.CodeAnalysis.Shared;

namespace NextUnit.Generator.Models;

internal sealed record TestMethodDescriptor
{
    public TestMethodDescriptor(
        string id,
        string displayName,
        string fullyQualifiedTypeName,
        string methodName,
        bool hasOverloads,
        bool notInParallel,
        EquatableArray<string> constraintKeys,
        string? parallelGroup,
        int? parallelLimit,
        EquatableArray<string> dependencies,
        EquatableArray<DependencyDescriptor> dependencyInfos,
        bool isSkipped,
        string? skipReason,
        string? skipCondition,
        bool isExplicit,
        string? explicitReason,
        EquatableArray<ArgumentSet> argumentSets,
        KeyedDataSignature keyedSignature,
        EquatableArray<TestDataSource> testDataSources,
        EquatableArray<ClassDataSource> classDataSources,
        EquatableArray<ParameterDescriptor> parameters,
        EquatableArray<string> categories,
        EquatableArray<string> tags,
        bool isStatic,
        MethodReturnKind returnKind,
        bool acceptsCancellationToken,
        TestClassConstructorKind constructorKind,
        bool requiresTestOutput,
        bool requiresTestContext,
        int? timeoutMs,
        int? retryCount,
        int retryDelayMs,
        string? retryPolicyTypeName,
        bool isFlaky,
        string? flakyReason,
        string? customDisplayName,
        string? displayNameFormatterType,
        int? repeatCount,
        EquatableArray<MatrixParameterDescriptor> matrixParameters,
        EquatableArray<MatrixExclusionDescriptor> matrixExclusions,
        EquatableArray<ParameterDataSourceDescriptor> combinedParameterSources,
        int priority,
        string? cultureName,
        string? uiCultureName,
        EquatableArray<LifecycleMethodDescriptor> inheritedLifecycleMethods,
        string? unreachableTypeName)
    {
        Id = id;
        DisplayName = displayName;
        FullyQualifiedTypeName = fullyQualifiedTypeName;
        MethodName = methodName;
        HasOverloads = hasOverloads;
        NotInParallel = notInParallel;
        ConstraintKeys = constraintKeys;
        ParallelGroup = parallelGroup;
        ParallelLimit = parallelLimit;
        Dependencies = dependencies;
        DependencyInfos = dependencyInfos;
        IsSkipped = isSkipped;
        SkipReason = skipReason;
        SkipCondition = skipCondition;
        IsExplicit = isExplicit;
        ExplicitReason = explicitReason;
        ArgumentSets = argumentSets;
        KeyedSignature = keyedSignature;
        TestDataSources = testDataSources;
        ClassDataSources = classDataSources;
        Parameters = parameters;
        Categories = categories;
        Tags = tags;
        IsStatic = isStatic;
        ReturnKind = returnKind;
        AcceptsCancellationToken = acceptsCancellationToken;
        ConstructorKind = constructorKind;
        RequiresTestOutput = requiresTestOutput;
        RequiresTestContext = requiresTestContext;
        TimeoutMs = timeoutMs;
        RetryCount = retryCount;
        RetryDelayMs = retryDelayMs;
        RetryPolicyTypeName = retryPolicyTypeName;
        IsFlaky = isFlaky;
        FlakyReason = flakyReason;
        CustomDisplayName = customDisplayName;
        DisplayNameFormatterType = displayNameFormatterType;
        RepeatCount = repeatCount;
        MatrixParameters = matrixParameters;
        MatrixExclusions = matrixExclusions;
        CombinedParameterSources = combinedParameterSources;
        Priority = priority;
        CultureName = cultureName;
        UICultureName = uiCultureName;
        InheritedLifecycleMethods = inheritedLifecycleMethods;
        UnreachableTypeName = unreachableTypeName;
    }

    public string Id { get; }
    public string DisplayName { get; }
    public string FullyQualifiedTypeName { get; }
    public string MethodName { get; }
    public bool HasOverloads { get; }
    public int? MetadataIndex { get; private set; }

    public TestMethodDescriptor WithMetadataIndex(int index) => this with { MetadataIndex = index };

    public int DataParameterCount => Parameters.Length - (AcceptsCancellationToken ? 1 : 0);
    public bool NotInParallel { get; }
    public EquatableArray<string> ConstraintKeys { get; }
    public string? ParallelGroup { get; }
    public int? ParallelLimit { get; }
    public EquatableArray<string> Dependencies { get; }
    public EquatableArray<DependencyDescriptor> DependencyInfos { get; }
    public bool IsSkipped { get; }
    public string? SkipReason { get; }
    public string? SkipCondition { get; }
    public bool IsExplicit { get; }
    public string? ExplicitReason { get; }
    public EquatableArray<ArgumentSet> ArgumentSets { get; }
    public KeyedDataSignature KeyedSignature { get; }
    public bool HasKeyedData => KeyedSignature != KeyedDataSignature.NotUsed;
    public EquatableArray<TestDataSource> TestDataSources { get; }
    public EquatableArray<ClassDataSource> ClassDataSources { get; }
    public EquatableArray<ParameterDescriptor> Parameters { get; }
    public EquatableArray<string> Categories { get; }
    public EquatableArray<string> Tags { get; }
    public bool IsStatic { get; }
    public MethodReturnKind ReturnKind { get; }
    public bool AcceptsCancellationToken { get; }
    public TestClassConstructorKind ConstructorKind { get; }
    public bool RequiresTestOutput { get; }
    public bool RequiresTestContext { get; }
    public int? TimeoutMs { get; }
    public int? RetryCount { get; }
    public int RetryDelayMs { get; }
    public string? RetryPolicyTypeName { get; }
    public bool IsFlaky { get; }
    public string? FlakyReason { get; }
    public string? CustomDisplayName { get; }
    public string? DisplayNameFormatterType { get; }
    public int? RepeatCount { get; }
    public EquatableArray<MatrixParameterDescriptor> MatrixParameters { get; }
    public EquatableArray<MatrixExclusionDescriptor> MatrixExclusions { get; }
    public EquatableArray<ParameterDataSourceDescriptor> CombinedParameterSources { get; }
    public int Priority { get; }
    public string? CultureName { get; }
    public string? UICultureName { get; }

    public EquatableArray<LifecycleMethodDescriptor> InheritedLifecycleMethods { get; }

    public string? UnreachableTypeName { get; }
}

internal sealed record LifecycleMethodDescriptor
{
    public LifecycleMethodDescriptor(
        string fullyQualifiedTypeName,
        string invocationTypeName,
        string methodName,
        string overrideRootId,
        bool isReachable,
        bool isExplicitInterfaceImplementation,
        EquatableArray<int> beforeScopes,
        EquatableArray<int> afterScopes,
        bool isStatic,
        MethodReturnKind returnKind,
        bool acceptsCancellationToken)
    {
        FullyQualifiedTypeName = fullyQualifiedTypeName;
        InvocationTypeName = invocationTypeName;
        MethodName = methodName;
        OverrideRootId = overrideRootId;
        IsReachable = isReachable;
        IsExplicitInterfaceImplementation = isExplicitInterfaceImplementation;
        BeforeScopes = beforeScopes;
        AfterScopes = afterScopes;
        IsStatic = isStatic;
        ReturnKind = returnKind;
        AcceptsCancellationToken = acceptsCancellationToken;
    }

    public string FullyQualifiedTypeName { get; }

    // The declaring type, because a derived method declared with new would otherwise capture the call.
    public string InvocationTypeName { get; }

    public string MethodName { get; }

    // Matching by name would merge overloads and methods that C# keeps apart.
    public string OverrideRootId { get; }

    public bool IsReachable { get; }

    public bool IsExplicitInterfaceImplementation { get; }

    public EquatableArray<int> BeforeScopes { get; }
    public EquatableArray<int> AfterScopes { get; }
    public bool IsStatic { get; }
    public MethodReturnKind ReturnKind { get; }
    public bool AcceptsCancellationToken { get; }
}

internal enum TestClassConstructorKind
{
    None,

    // Kept apart from None: a private constructor still has the reflection fallback, an abstract class has not.
    Uninstantiable,
    Parameterless,
    Context,
    Output,
    ContextAndOutput,
    OutputAndContext
}

internal enum DataSourceMemberKind
{
    Unknown,
    Method,
    Property,
    Field
}

internal sealed record TestDataSource
{
    public TestDataSource(
        string memberName,
        string? memberTypeName,
        string? declaringTypeName,
        DataSourceMemberKind memberKind,
        DataSourceShape shape,
        string? rowTypeName,
        bool acceptsCancellationToken,
        bool deferredEnumeration,
        string? unreachableMemberTypeName = null)
    {
        MemberName = memberName;
        MemberTypeName = memberTypeName;
        DeclaringTypeName = declaringTypeName;
        MemberKind = memberKind;
        Shape = shape;
        RowTypeName = rowTypeName;
        AcceptsCancellationToken = acceptsCancellationToken;
        DeferredEnumeration = deferredEnumeration;
        UnreachableMemberTypeName = unreachableMemberTypeName;
    }

    public string MemberName { get; }
    public string? MemberTypeName { get; }

    // Not MemberTypeName, because the runtime builds the row ID prefix from that one.
    public string? DeclaringTypeName { get; }

    public DataSourceMemberKind MemberKind { get; }

    public string? UnreachableMemberTypeName { get; }

    public DataSourceShape Shape { get; }

    public string? RowTypeName { get; }

    public bool AcceptsCancellationToken { get; }

    public bool DeferredEnumeration { get; }
}

internal sealed record DependencyDescriptor
{
    public DependencyDescriptor(string dependsOnId, bool proceedOnFailure)
    {
        DependsOnId = dependsOnId;
        ProceedOnFailure = proceedOnFailure;
    }

    public string DependsOnId { get; }
    public bool ProceedOnFailure { get; }
}

internal sealed record MatrixParameterDescriptor
{
    public MatrixParameterDescriptor(int parameterIndex, string parameterName, EquatableArray<ConstantValue> values)
    {
        ParameterIndex = parameterIndex;
        ParameterName = parameterName;
        Values = values;
    }

    public int ParameterIndex { get; }
    public string ParameterName { get; }
    public EquatableArray<ConstantValue> Values { get; }
}

internal sealed record MatrixExclusionDescriptor
{
    public MatrixExclusionDescriptor(EquatableArray<ConstantValue> values)
    {
        Values = values;
    }

    public EquatableArray<ConstantValue> Values { get; }
}

internal sealed record ClassDataSource
{
    public ClassDataSource(string typeName, string metadataName, int sharedType, string? key, string? rowTypeName)
    {
        TypeName = typeName;
        MetadataName = metadataName;
        SharedType = sharedType;
        Key = key;
        RowTypeName = rowTypeName;
    }

    public string TypeName { get; }
    public string MetadataName { get; }

    public int SharedType { get; }

    public string? Key { get; }

    public string? RowTypeName { get; }
}

internal enum ParameterDataSourceKind
{
    Inline,

    Member,

    Class
}

internal sealed record ParameterDataSourceDescriptor
{
    public ParameterDataSourceDescriptor(
        int parameterIndex,
        string parameterName,
        ParameterDataSourceKind kind,
        EquatableArray<ConstantValue> inlineValues,
        string? memberName,
        string? memberTypeName,
        string? declaringTypeName,
        DataSourceMemberKind memberKind,
        string? classTypeName,
        int sharedType,
        string? sharedKey,
        string? unreachableMemberTypeName = null)
    {
        ParameterIndex = parameterIndex;
        ParameterName = parameterName;
        Kind = kind;
        InlineValues = inlineValues;
        MemberName = memberName;
        MemberTypeName = memberTypeName;
        DeclaringTypeName = declaringTypeName;
        MemberKind = memberKind;
        ClassTypeName = classTypeName;
        SharedType = sharedType;
        SharedKey = sharedKey;
        UnreachableMemberTypeName = unreachableMemberTypeName;
    }

    public string? UnreachableMemberTypeName { get; }

    public int ParameterIndex { get; }

    public string ParameterName { get; }

    public ParameterDataSourceKind Kind { get; }

    public EquatableArray<ConstantValue> InlineValues { get; }

    public string? MemberName { get; }

    public string? MemberTypeName { get; }

    public string? DeclaringTypeName { get; }

    public DataSourceMemberKind MemberKind { get; }

    public string? ClassTypeName { get; }

    public int SharedType { get; }

    public string? SharedKey { get; }
}
