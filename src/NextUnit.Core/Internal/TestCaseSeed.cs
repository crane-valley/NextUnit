using System.Diagnostics.CodeAnalysis;

namespace NextUnit.Internal;

internal sealed class TestCaseSeed
{
    internal string? DeferredGroupUid { get; init; }

    public TestCaseSeed(TestDataDescriptor descriptor)
    {
        TestClass = descriptor.TestClass;
        MethodName = descriptor.MethodName;
        MethodMetadata = descriptor.MethodMetadata;
        ParameterTypes = descriptor.ParameterTypes;
        ExpectedArguments = descriptor.DeclaredParameters is null ? null : GetArgumentCount(ParameterTypes);
        TestClassFactory = descriptor.TestClassFactory;
        TestMethodWithArguments = descriptor.TestMethodWithArguments;
        Lifecycle = descriptor.Lifecycle;
        Parallel = descriptor.Parallel;
        Dependencies = descriptor.Dependencies;
        DependencyInfos = descriptor.DependencyInfos;
        IsSkipped = descriptor.IsSkipped;
        SkipReason = descriptor.SkipReason;
        SkipCondition = descriptor.SkipCondition;
        IsExplicit = descriptor.IsExplicit;
        ExplicitReason = descriptor.ExplicitReason;
        Categories = descriptor.Categories;
        Tags = descriptor.Tags;
        RequiresTestOutput = descriptor.RequiresTestOutput;
        RequiresTestContext = descriptor.RequiresTestContext;
        TimeoutMs = descriptor.TimeoutMs;
        Retry = descriptor.Retry;
        Culture = descriptor.Culture;
        CustomDisplayNameTemplate = descriptor.CustomDisplayNameTemplate;
        DisplayNameFormatterType = descriptor.DisplayNameFormatterType;
        Priority = descriptor.Priority;
    }

    public TestCaseSeed(ClassDataSourceDescriptor descriptor)
    {
        TestClass = descriptor.TestClass;
        MethodName = descriptor.MethodName;
        MethodMetadata = descriptor.MethodMetadata;
        ParameterTypes = descriptor.ParameterTypes;
        ExpectedArguments = descriptor.DeclaredParameters is null ? null : GetArgumentCount(ParameterTypes);
        TestClassFactory = descriptor.TestClassFactory;
        TestMethodWithArguments = descriptor.TestMethodWithArguments;
        Lifecycle = descriptor.Lifecycle;
        Parallel = descriptor.Parallel;
        Dependencies = descriptor.Dependencies;
        DependencyInfos = descriptor.DependencyInfos;
        IsSkipped = descriptor.IsSkipped;
        SkipReason = descriptor.SkipReason;
        SkipCondition = descriptor.SkipCondition;
        IsExplicit = descriptor.IsExplicit;
        ExplicitReason = descriptor.ExplicitReason;
        Categories = descriptor.Categories;
        Tags = descriptor.Tags;
        RequiresTestOutput = descriptor.RequiresTestOutput;
        RequiresTestContext = descriptor.RequiresTestContext;
        TimeoutMs = descriptor.TimeoutMs;
        Retry = descriptor.Retry;
        Culture = descriptor.Culture;
        CustomDisplayNameTemplate = descriptor.CustomDisplayNameTemplate;
        DisplayNameFormatterType = descriptor.DisplayNameFormatterType;
        Priority = descriptor.Priority;
    }

    public TestCaseSeed(CombinedDataSourceDescriptor descriptor)
    {
        TestClass = descriptor.TestClass;
        MethodName = descriptor.MethodName;
        MethodMetadata = descriptor.MethodMetadata;
        ParameterTypes = descriptor.ParameterTypes;
        ExpectedArguments = descriptor.DeclaredParameters is null ? null : GetArgumentCount(ParameterTypes);
        TestClassFactory = descriptor.TestClassFactory;
        TestMethodWithArguments = descriptor.TestMethodWithArguments;
        Lifecycle = descriptor.Lifecycle;
        Parallel = descriptor.Parallel;
        Dependencies = descriptor.Dependencies;
        DependencyInfos = descriptor.DependencyInfos;
        IsSkipped = descriptor.IsSkipped;
        SkipReason = descriptor.SkipReason;
        SkipCondition = descriptor.SkipCondition;
        IsExplicit = descriptor.IsExplicit;
        ExplicitReason = descriptor.ExplicitReason;
        Categories = descriptor.Categories;
        Tags = descriptor.Tags;
        RequiresTestOutput = descriptor.RequiresTestOutput;
        RequiresTestContext = descriptor.RequiresTestContext;
        TimeoutMs = descriptor.TimeoutMs;
        Retry = descriptor.Retry;
        Culture = descriptor.Culture;
        CustomDisplayNameTemplate = descriptor.CustomDisplayNameTemplate;
        DisplayNameFormatterType = descriptor.DisplayNameFormatterType;
        Priority = descriptor.Priority;
    }

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods)]
    public Type TestClass { get; }

    public string MethodName { get; }

    private TestMethodMetadata? MethodMetadata { get; }

    public Type[] ParameterTypes { get; }

    private int? ExpectedArguments { get; }

    private static int GetArgumentCount(Type[] types) =>
        types.Length > 0 && types[^1] == typeof(CancellationToken) ? types.Length - 1 : types.Length;

    public TestClassFactoryDelegate? TestClassFactory { get; }

    public TestMethodWithArgumentsDelegate? TestMethodWithArguments { get; }

    public LifecycleInfo Lifecycle { get; }

    public ParallelInfo Parallel { get; }

    public IReadOnlyList<TestCaseId> Dependencies { get; }

    public IReadOnlyList<DependencyInfo> DependencyInfos { get; }

    public bool IsSkipped { get; }

    public string? SkipReason { get; }

    private Func<string?>? SkipCondition { get; }

    public bool IsExplicit { get; }

    public string? ExplicitReason { get; }

    public IReadOnlyList<string> Categories { get; }

    public IReadOnlyList<string> Tags { get; }

    public bool RequiresTestOutput { get; }

    public bool RequiresTestContext { get; }

    public int? TimeoutMs { get; }

    public RetryInfo Retry { get; }

    public TestCultureInfo Culture { get; }

    public string? CustomDisplayNameTemplate { get; }

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public Type? DisplayNameFormatterType { get; }

    public int Priority { get; }

    public TestMethodWithArgumentsDelegate? ResolveTestInvoker() =>
        TestMethodWithArguments ??
        ReflectionTestInvokerFactory.Create(TestClass, MethodName, ParameterTypes);

    public TestCaseDescriptor CreateTestCase(
        string testId,
        object?[] arguments,
        int argumentSetIndex,
        TestMethodWithArgumentsDelegate? testMethod,
        ResolvedTestDataRow? row = null,
        int? repeatIndex = null)
    {
        var reference = row?.Reference;
        if (reference is null && ExpectedArguments is int expected && arguments.Length != expected)
        {
            var error = $"Test '{testId}' expects {expected} argument(s), but row {argumentSetIndex} provided {arguments.Length}.";
            testMethod = (_, _, _) => throw new ArgumentException(error);
        }

        // The UID already names the source, row and repeat, and using it avoids evaluating the arguments.
        string displayName = testId;
        if (!DiagnosticPolicy.Structural)
        {
            displayName = row?.DisplayName ?? DisplayNameBuilder.Build(
                MethodName,
                CustomDisplayNameTemplate,
                DisplayNameFormatterType,
                TestClass,
                arguments,
                argumentSetIndex);

            if (repeatIndex is { } iteration)
            {
                displayName = $"{displayName} (Repeat #{iteration + 1})";
            }
        }

        return new TestCaseDescriptor
        {
            Id = new TestCaseId(testId),
            DeferredGroupUid = DeferredGroupUid,
            DisplayName = displayName,
            TestClass = TestClass,
            MethodName = MethodName,
            MethodMetadata = MethodMetadata,
            TestMethodWithArguments = testMethod,
            TestClassFactory = TestClassFactory,
            Lifecycle = Lifecycle,
            Parallel = Parallel,
            Dependencies = Dependencies,
            DependencyInfos = DependencyInfos,
            IsSkipped = IsSkipped || row?.SkipReason is not null,
            SkipReason = SkipReason ?? row?.SkipReason,
            SkipCondition = SkipCondition,
            IsExplicit = IsExplicit,
            ExplicitReason = ExplicitReason,
            Arguments = reference is null ? arguments : null,
            DataRequest = reference is null ? null : new TestDataRequest(reference, ExpectedArguments),
            IsKeyedRow = row?.Key is not null,
            Categories = row is null ? Categories : TestDataRowMetadata.MergeLabels(Categories, row.Value.Categories),
            Tags = row is null ? Tags : TestDataRowMetadata.MergeLabels(Tags, row.Value.Tags),
            RequiresTestOutput = RequiresTestOutput,
            RequiresTestContext = RequiresTestContext,
            TimeoutMs = TimeoutMs,
            Retry = Retry,
            Culture = Culture,
            CustomDisplayNameTemplate = CustomDisplayNameTemplate,
            DisplayNameFormatterType = DisplayNameFormatterType,
            Priority = Priority,
            RepeatIndex = repeatIndex
        };
    }

    public TestCaseDescriptor CreateDeferredPlaceholder(string testId, TestDataDescriptor source)
    {
        return new TestCaseDescriptor
        {
            Id = new TestCaseId(testId),
            DisplayName = $"{source.DisplayName} (deferred data source: {source.DataSourceName})",
            TestClass = TestClass,
            MethodName = MethodName,
            MethodMetadata = MethodMetadata,
            TestClassFactory = TestClassFactory,
            Lifecycle = Lifecycle,
            Parallel = Parallel,
            Dependencies = Dependencies,
            DependencyInfos = DependencyInfos,
            IsSkipped = IsSkipped,
            SkipReason = SkipReason,
            SkipCondition = SkipCondition,
            IsExplicit = IsExplicit,
            ExplicitReason = ExplicitReason,
            Categories = Categories,
            Tags = Tags,
            RequiresTestOutput = RequiresTestOutput,
            RequiresTestContext = RequiresTestContext,
            TimeoutMs = TimeoutMs,
            Retry = Retry,
            Culture = Culture,
            CustomDisplayNameTemplate = CustomDisplayNameTemplate,
            DisplayNameFormatterType = DisplayNameFormatterType,
            Priority = Priority,
            DeferredGroupUid = testId,
            DeferredDataSource = source
        };
    }
}
