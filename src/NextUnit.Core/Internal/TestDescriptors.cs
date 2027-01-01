using System.Diagnostics.CodeAnalysis;
using NextUnit.Core;

namespace NextUnit.Internal;

public sealed record TestCaseId(string Value);

internal enum TestOutcome
{
    NotRun,

    Skipped,

    Passed,

    Failed,

    Error
}

public delegate Task TestMethodDelegate(object instance, CancellationToken cancellationToken);

public delegate Task TestMethodWithArgumentsDelegate(
    object instance,
    object?[] arguments,
    CancellationToken cancellationToken);

public delegate object TestClassFactoryDelegate(ITestOutput output, ITestContext context);

public delegate object? DataSourceProviderDelegate();

public delegate IAsyncEnumerable<object?> AsyncDataSourceProviderDelegate(CancellationToken cancellationToken);

public delegate IEnumerable<object?>? DataSourceRowReaderDelegate(object source);

public delegate IRetryPolicy RetryPolicyFactoryDelegate();

public delegate Task LifecycleMethodDelegate(object instance, CancellationToken cancellationToken);

public sealed class LifecycleLevel
{
    public int BeforeCount { get; init; }

    public int AfterCount { get; init; }
}

public sealed class LifecycleInfo
{
    internal static LifecycleInfo None { get; } = new();

    public TestClassFactoryDelegate? ClassInstanceFactory { get; init; }

    public IReadOnlyList<LifecycleMethodDelegate> BeforeTestMethods { get; init; } = Array.Empty<LifecycleMethodDelegate>();

    public IReadOnlyList<LifecycleMethodDelegate> AfterTestMethods { get; init; } = Array.Empty<LifecycleMethodDelegate>();

    public IReadOnlyList<LifecycleMethodDelegate> BeforeClassMethods { get; init; } = Array.Empty<LifecycleMethodDelegate>();

    public IReadOnlyList<LifecycleMethodDelegate> AfterClassMethods { get; init; } = Array.Empty<LifecycleMethodDelegate>();

    public IReadOnlyList<LifecycleMethodDelegate> BeforeAssemblyMethods { get; init; } = Array.Empty<LifecycleMethodDelegate>();

    public IReadOnlyList<LifecycleMethodDelegate> AfterAssemblyMethods { get; init; } = Array.Empty<LifecycleMethodDelegate>();

    public IReadOnlyList<LifecycleMethodDelegate> BeforeSessionMethods { get; init; } = Array.Empty<LifecycleMethodDelegate>();

    public IReadOnlyList<LifecycleMethodDelegate> AfterSessionMethods { get; init; } = Array.Empty<LifecycleMethodDelegate>();

    // Empty means one level with every hook. AfterTestMethods is stored derived to base, so the
    // levels consume it in reverse.
    public IReadOnlyList<LifecycleLevel> TestLevels { get; init; } = Array.Empty<LifecycleLevel>();

    public IReadOnlyList<LifecycleLevel> ClassLevels { get; init; } = Array.Empty<LifecycleLevel>();
}

public sealed class ParallelInfo
{
    public bool NotInParallel { get; init; }

    public IReadOnlyList<string> ConstraintKeys { get; init; } = Array.Empty<string>();

    public string? ParallelGroup { get; init; }

    public int? ParallelLimit { get; init; }
}

public sealed class DependencyInfo
{
    public TestCaseId DependsOnId { get; init; } = new("");

    public bool ProceedOnFailure { get; init; }
}

public sealed class RetryInfo
{
    public int? Count { get; init; }

    public int DelayMs { get; init; }

    public RetryPolicyFactoryDelegate? PolicyFactory { get; init; }

    public bool IsFlaky { get; init; }

    public string? FlakyReason { get; init; }
}

// Names, not CultureInfo: a culture missing on this machine must fail one test, not the static
// initializer of the whole registry.
public sealed class TestCultureInfo
{
    internal static TestCultureInfo None { get; } = new();

    public string? CultureName { get; init; }

    public string? UICultureName { get; init; }
}

public sealed class TestCaseDescriptor
{
    private static readonly TestCaseId _emptyId = new("");
    private static readonly ParallelInfo _emptyParallel = new();
    private static readonly RetryInfo _emptyRetry = new();

    public TestCaseDescriptor()
    {
    }

    internal TestCaseDescriptor(TestCaseDescriptor other)
    {
        Id = other.Id;
        DisplayName = other.DisplayName;
        TestClass = other.TestClass;
        MethodName = other.MethodName;
        MethodMetadata = other.MethodMetadata;
        TestMethod = other.TestMethod;
        TestMethodWithArguments = other.TestMethodWithArguments;
        TestClassFactory = other.TestClassFactory;
        Lifecycle = other.Lifecycle;
        Parallel = other.Parallel;
        Dependencies = other.Dependencies;
        DependencyInfos = other.DependencyInfos;
        IsSkipped = other.IsSkipped;
        SkipReason = other.SkipReason;
        SkipCondition = other.SkipCondition;
        IsExplicit = other.IsExplicit;
        ExplicitReason = other.ExplicitReason;
        Arguments = other.Arguments;
        DataRequest = other.DataRequest;
        IsKeyedRow = other.IsKeyedRow;
        Categories = other.Categories;
        Tags = other.Tags;
        RequiresTestOutput = other.RequiresTestOutput;
        RequiresTestContext = other.RequiresTestContext;
        TimeoutMs = other.TimeoutMs;
        RepeatIndex = other.RepeatIndex;
        Retry = other.Retry;
        Culture = other.Culture;
        CustomDisplayNameTemplate = other.CustomDisplayNameTemplate;
        DisplayNameFormatterType = other.DisplayNameFormatterType;
        Priority = other.Priority;
        DeferredDataSource = other.DeferredDataSource;
        DeferredGroupUid = other.DeferredGroupUid;
    }

    public TestCaseId Id { get; init; } = _emptyId;

    public string DisplayName
    {
        // Generated argument cases carry a preformatted literal and bypass TestCaseSeed.
        get => DiagnosticPolicy.Structural && (Arguments is { Length: > 0 } || DataRequest is not null)
            ? Id is { Value.Length: > 0 } ? Id.Value : MethodName
            : field;
        init;
    } = "";

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods)]
    public Type TestClass { get; init; } = typeof(object);

    public string MethodName { get; init; } = "";

    public TestMethodMetadata? MethodMetadata { get; init; }

    public TestMethodDelegate? TestMethod { get; init; }

    public TestMethodWithArgumentsDelegate? TestMethodWithArguments { get; init; }

    public TestClassFactoryDelegate? TestClassFactory { get; init; }

    public LifecycleInfo Lifecycle { get; init; } = LifecycleInfo.None;

    public ParallelInfo Parallel { get; init; } = _emptyParallel;

    public IReadOnlyList<TestCaseId> Dependencies { get; init; } = Array.Empty<TestCaseId>();

    public IReadOnlyList<DependencyInfo> DependencyInfos { get; init; } = Array.Empty<DependencyInfo>();

    public bool IsSkipped { get; init; }

    public string? SkipReason { get; init; }

    internal Func<string?>? SkipCondition { get; init; }

    public bool IsExplicit { get; init; }

    public string? ExplicitReason { get; init; }

    public object?[]? Arguments { get; init; }

    internal TestDataRequest? DataRequest { get; init; }

    public bool IsKeyedRow { get; init; }

    public IReadOnlyList<string> Categories { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();

    public bool RequiresTestOutput { get; init; }

    public bool RequiresTestContext { get; init; }

    public int? TimeoutMs { get; init; }

    public int? RepeatIndex { get; init; }

    public RetryInfo Retry { get; init; } = _emptyRetry;

    public TestCultureInfo Culture { get; init; } = TestCultureInfo.None;

    public string? CustomDisplayNameTemplate { get; init; }

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public Type? DisplayNameFormatterType { get; init; }

    public int Priority { get; init; }

    public TestDataDescriptor? DeferredDataSource { get; init; }

    internal string? DeferredGroupUid { get; init; }

    public TestCaseDescriptor WithSkipReason(string reason) => new(this)
    {
        IsSkipped = true,
        SkipReason = reason
    };
}

public sealed class TestDataDescriptor
{
    public string BaseId { get; init; } = "";

    public string DisplayName { get; init; } = "";

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)]
    public Type TestClass { get; init; } = typeof(object);

    public string MethodName { get; init; } = "";

    public TestMethodMetadata? MethodMetadata { get; init; }

    public TestClassFactoryDelegate? TestClassFactory { get; init; }

    public TestMethodWithArgumentsDelegate? TestMethodWithArguments { get; init; }

    public string DataSourceName { get; init; } = "";

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)]
    public Type? DataSourceType { get; init; }

    public DataSourceProviderDelegate? DataSourceProvider { get; init; }

    public AsyncDataSourceProviderDelegate? AsyncDataSourceProvider { get; init; }

    public bool DeferredEnumeration { get; init; }

    public int? RepeatCount { get; init; }

    public LifecycleInfo Lifecycle { get; init; } = new();

    public ParallelInfo Parallel { get; init; } = new();

    public IReadOnlyList<TestCaseId> Dependencies { get; init; } = Array.Empty<TestCaseId>();

    public IReadOnlyList<DependencyInfo> DependencyInfos { get; init; } = Array.Empty<DependencyInfo>();

    public bool IsSkipped { get; init; }

    public string? SkipReason { get; init; }

    internal Func<string?>? SkipCondition { get; init; }

    public bool IsExplicit { get; init; }

    public string? ExplicitReason { get; init; }

    public IReadOnlyList<string> Categories { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();

    public Type[] ParameterTypes
    {
        get => DeclaredParameters ?? [];
        init => DeclaredParameters = value;
    }

    // Hand-built descriptors may omit the signature. An explicit empty one still requires zero arguments.
    internal Type[]? DeclaredParameters { get; private init; }

    public bool RequiresTestOutput { get; init; }

    public bool RequiresTestContext { get; init; }

    public int? TimeoutMs { get; init; }

    public RetryInfo Retry { get; init; } = new();

    public TestCultureInfo Culture { get; init; } = TestCultureInfo.None;

    public string? CustomDisplayNameTemplate { get; init; }

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public Type? DisplayNameFormatterType { get; init; }

    public int Priority { get; init; }
}

public enum ParameterDataSourceKind
{
    Inline,

    Member,

    Class
}

public sealed class ParameterDataSource
{
    public int ParameterIndex { get; init; }

    public string ParameterName { get; init; } = "";

    public ParameterDataSourceKind Kind { get; init; }

    public object?[]? InlineValues { get; init; }

    public string? MemberName { get; init; }

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)]
    public Type? MemberType { get; init; }

    public DataSourceProviderDelegate? MemberProvider { get; init; }

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public Type? ClassDataSourceType { get; init; }

    public DataSourceProviderDelegate? ClassDataSourceFactory { get; init; }

    public SharedType SharedType { get; init; } = SharedType.None;

    public string? SharedKey { get; init; }
}

public sealed class CombinedDataSourceDescriptor
{
    public string BaseId { get; init; } = "";

    public string DisplayName { get; init; } = "";

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)]
    public Type TestClass { get; init; } = typeof(object);

    public string MethodName { get; init; } = "";

    public TestMethodMetadata? MethodMetadata { get; init; }

    public TestClassFactoryDelegate? TestClassFactory { get; init; }

    public TestMethodWithArgumentsDelegate? TestMethodWithArguments { get; init; }

    public ParameterDataSource[] ParameterSources { get; init; } = [];

    public Type[] ParameterTypes
    {
        get => DeclaredParameters ?? [];
        init => DeclaredParameters = value;
    }

    internal Type[]? DeclaredParameters { get; private init; }

    public int? RepeatCount { get; init; }

    public LifecycleInfo Lifecycle { get; init; } = new();

    public ParallelInfo Parallel { get; init; } = new();

    public IReadOnlyList<TestCaseId> Dependencies { get; init; } = Array.Empty<TestCaseId>();

    public IReadOnlyList<DependencyInfo> DependencyInfos { get; init; } = Array.Empty<DependencyInfo>();

    public bool IsSkipped { get; init; }

    public string? SkipReason { get; init; }

    internal Func<string?>? SkipCondition { get; init; }

    public bool IsExplicit { get; init; }

    public string? ExplicitReason { get; init; }

    public IReadOnlyList<string> Categories { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();

    public bool RequiresTestOutput { get; init; }

    public bool RequiresTestContext { get; init; }

    public int? TimeoutMs { get; init; }

    public RetryInfo Retry { get; init; } = new();

    public TestCultureInfo Culture { get; init; } = TestCultureInfo.None;

    public string? CustomDisplayNameTemplate { get; init; }

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public Type? DisplayNameFormatterType { get; init; }

    public int Priority { get; init; }
}

public sealed class ClassDataSourceDescriptor
{
    public string BaseId { get; init; } = "";

    public string DisplayName { get; init; } = "";

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods)]
    public Type TestClass { get; init; } = typeof(object);

    public string MethodName { get; init; } = "";

    public TestMethodMetadata? MethodMetadata { get; init; }

    public TestClassFactoryDelegate? TestClassFactory { get; init; }

    public TestMethodWithArgumentsDelegate? TestMethodWithArguments { get; init; }

    public Type[] DataSourceTypes { get; init; } = [];

    public DataSourceProviderDelegate?[] DataSourceFactories { get; init; } = [];

    public DataSourceRowReaderDelegate?[] DataSourceRowReaders { get; init; } = [];

    public SharedType SharedType { get; init; } = SharedType.None;

    public string? SharedKey { get; init; }

    public int? RepeatCount { get; init; }

    public LifecycleInfo Lifecycle { get; init; } = new();

    public ParallelInfo Parallel { get; init; } = new();

    public IReadOnlyList<TestCaseId> Dependencies { get; init; } = Array.Empty<TestCaseId>();

    public IReadOnlyList<DependencyInfo> DependencyInfos { get; init; } = Array.Empty<DependencyInfo>();

    public bool IsSkipped { get; init; }

    public string? SkipReason { get; init; }

    internal Func<string?>? SkipCondition { get; init; }

    public bool IsExplicit { get; init; }

    public string? ExplicitReason { get; init; }

    public IReadOnlyList<string> Categories { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();

    public Type[] ParameterTypes
    {
        get => DeclaredParameters ?? [];
        init => DeclaredParameters = value;
    }

    internal Type[]? DeclaredParameters { get; private init; }

    public bool RequiresTestOutput { get; init; }

    public bool RequiresTestContext { get; init; }

    public int? TimeoutMs { get; init; }

    public RetryInfo Retry { get; init; } = new();

    public TestCultureInfo Culture { get; init; } = TestCultureInfo.None;

    public string? CustomDisplayNameTemplate { get; init; }

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public Type? DisplayNameFormatterType { get; init; }

    public int Priority { get; init; }
}
