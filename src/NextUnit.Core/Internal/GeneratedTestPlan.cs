using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using NextUnit.Shared;

namespace NextUnit.Internal;

[EditorBrowsable(EditorBrowsableState.Never)]
public static class GeneratedTestPlan
{
    private const int MaxKeyLength = 32;

    private static readonly TestClassFactoryDelegate _noInstance = static (_, _) => null!;

    public static TestCaseDescriptor[] ReadCases(
        ReadOnlySpan<byte> plan,
        int count,
        Func<int, GeneratedTestClass> createClass,
        TestMethodMetadata[]? methods)
    {
        ArgumentNullException.ThrowIfNull(createClass);
        ReadVersion(ref plan);

        var cases = new TestCaseDescriptor[count];
        int added = 0, classes = 0, method = 0, call = 0;
        int? repeat = null;
        string prefix = "", id = "";
        GeneratedTestClass target = null!;
        TestClassFactoryDelegate factory = null!;
        TestCaseDescriptor current = null!;

        while (!plan.IsEmpty)
        {
            var line = Take(ref plan, '\n');
            var record = ReadRecord(ref line);
            switch (record)
            {
                case TestPlanText.Class:
                    target = createClass(classes++);
                    factory = target.CreateInstance;
                    prefix = ReadText(line) + ".";
                    method = call = 0;
                    break;

                case TestPlanText.Test:
                case TestPlanText.Method:
                    current = ReadMethod(
                        line, prefix, target, factory, method++, methods,
                        record == TestPlanText.Test ? new Call(target, call).InvokeAsync : null, out repeat);
                    id = current.Id.Value;

                    if (record == TestPlanText.Test)
                    {
                        if (repeat is null)
                        {
                            cases[added++] = current;
                        }
                        else
                        {
                            AddRepeats(id, current.DisplayName, current.TestMethod!, repeat.Value, hasArguments: false);
                        }

                        call++;
                    }

                    break;

                case TestPlanText.Row:
                    var rowId = id + ReadText(Take(ref line, '\t'));
                    var displayName = ReadText(line);
                    TestMethodDelegate invoke = new Call(target, call).InvokeAsync;
                    if (repeat is null)
                    {
                        cases[added++] = new TestCaseDescriptor(current)
                        {
                            Id = new(rowId),
                            DisplayName = displayName,
                            TestMethod = invoke,
                            Arguments = target.GetArguments(call),
                        };
                    }
                    else
                    {
                        AddRepeats(rowId, displayName, invoke, repeat.Value, hasArguments: true);
                    }

                    call++;
                    break;

                default:
                    throw Unsupported(record.ToString());
            }
        }

        return cases;

        void AddRepeats(string baseId, string baseName, TestMethodDelegate invoke, int repeats, bool hasArguments)
        {
            for (var i = 0; i < repeats; i++)
            {
                cases[added++] = new TestCaseDescriptor(current)
                {
                    Id = new(string.Create(CultureInfo.InvariantCulture, $"{baseId}#{i}")),
                    DisplayName = string.Create(CultureInfo.InvariantCulture, $"{baseName} (Repeat #{i + 1})"),
                    TestMethod = invoke,
                    Arguments = hasArguments ? target.GetArguments(call) : null,
                    RepeatIndex = i,
                };
            }
        }
    }

    public static GeneratedTestSources ReadSources(
        ReadOnlySpan<byte> plan,
        Func<int, GeneratedTestClass> createClass,
        Type[][] parameterTypes,
        TestMethodMetadata[]? methods)
    {
        ArgumentNullException.ThrowIfNull(createClass);
        ArgumentNullException.ThrowIfNull(parameterTypes);
        ReadVersion(ref plan);

        var sources = new GeneratedTestSources();
        int classes = 0, method = 0;
        var prefix = "";
        GeneratedTestClass target = null!;
        TestClassFactoryDelegate factory = null!;
        var described = new List<SourceDescription>();

        while (!plan.IsEmpty)
        {
            var line = Take(ref plan, '\n');
            var record = ReadRecord(ref line);
            switch (record)
            {
                case TestPlanText.Class:
                    target = createClass(classes++);
                    factory = target.CreateInstance;
                    prefix = ReadText(line) + ".";
                    method = 0;
                    break;

                case TestPlanText.TestData:
                case TestPlanText.ClassData:
                case TestPlanText.Combined:
                    var types = parameterTypes[ReadNumber(Take(ref line, '\t'))];
                    TestMethodWithArgumentsDelegate invoke = new Call(target, method).InvokeAsync;
                    var settings = ReadMethod(line, prefix, target, factory, method++, methods, testMethod: null, out var repeat);
                    described.Clear();
                    while (!plan.IsEmpty && plan[0] == TestPlanText.Source)
                    {
                        line = Take(ref plan, '\n');
                        ReadRecord(ref line);
                        described.Add(ReadSource(line, target));
                    }

                    if (record == TestPlanText.TestData)
                    {
                        foreach (var source in described)
                        {
                            sources.TestDataList.Add(CreateTestData(settings, target, invoke, types, repeat, source));
                        }
                    }
                    else if (record == TestPlanText.ClassData)
                    {
                        sources.ClassDataList.Add(CreateClassData(settings, invoke, types, repeat, described));
                    }
                    else
                    {
                        sources.CombinedList.Add(CreateCombined(settings, target, invoke, types, repeat, described));
                    }

                    break;

                default:
                    throw Unsupported(record.ToString());
            }
        }

        return sources;
    }

    private static TestDataDescriptor CreateTestData(
        TestCaseDescriptor settings,
        GeneratedTestClass target,
        TestMethodWithArgumentsDelegate invoke,
        Type[] parameterTypes,
        int? repeat,
        SourceDescription source) => new()
        {
            BaseId = settings.Id.Value,
            DisplayName = settings.DisplayName,
            TestClass = target.TestClass,
            MethodName = settings.MethodName,
            MethodMetadata = settings.MethodMetadata,
            TestClassFactory = settings.TestClassFactory,
            TestMethodWithArguments = invoke,
            DataSourceName = source.MemberName!,
            DataSourceType = source.Type,
            DataSourceProvider = source.Bound && !source.Async ? source.Read.Get : null,
            AsyncDataSourceProvider = source.Async ? source.Read.GetAsync : null,
            DeferredEnumeration = source.Deferred,
            RepeatCount = repeat,
            ParameterTypes = parameterTypes,
            Lifecycle = settings.Lifecycle,
            Parallel = settings.Parallel,
            Dependencies = settings.Dependencies,
            DependencyInfos = settings.DependencyInfos,
            IsSkipped = settings.IsSkipped,
            SkipReason = settings.SkipReason,
            SkipCondition = settings.SkipCondition,
            IsExplicit = settings.IsExplicit,
            ExplicitReason = settings.ExplicitReason,
            Categories = settings.Categories,
            Tags = settings.Tags,
            RequiresTestOutput = settings.RequiresTestOutput,
            RequiresTestContext = settings.RequiresTestContext,
            TimeoutMs = settings.TimeoutMs,
            Retry = settings.Retry,
            Culture = settings.Culture,
            CustomDisplayNameTemplate = settings.CustomDisplayNameTemplate,
            DisplayNameFormatterType = settings.DisplayNameFormatterType,
            Priority = settings.Priority,
        };

    private static ClassDataSourceDescriptor CreateClassData(
        TestCaseDescriptor settings,
        TestMethodWithArgumentsDelegate invoke,
        Type[] parameterTypes,
        int? repeat,
        List<SourceDescription> sources) => new()
        {
            BaseId = settings.Id.Value,
            DisplayName = settings.DisplayName,
            TestClass = settings.TestClass,
            MethodName = settings.MethodName,
            MethodMetadata = settings.MethodMetadata,
            TestClassFactory = settings.TestClassFactory,
            TestMethodWithArguments = invoke,
            DataSourceTypes = sources.ConvertAll(static source => source.Type).ToArray(),
            DataSourceFactories = sources.ConvertAll<DataSourceProviderDelegate?>(static source => source.Read.Get).ToArray(),
            DataSourceRowReaders = sources.Exists(static source => source.RowReader)
                ? sources.ConvertAll<DataSourceRowReaderDelegate?>(static source => source.RowReader ? source.Read.ReadRows : null).ToArray()
                : [],
            SharedType = sources[0].Shared,
            SharedKey = sources[0].SharedKey,
            RepeatCount = repeat,
            ParameterTypes = parameterTypes,
            Lifecycle = settings.Lifecycle,
            Parallel = settings.Parallel,
            Dependencies = settings.Dependencies,
            DependencyInfos = settings.DependencyInfos,
            IsSkipped = settings.IsSkipped,
            SkipReason = settings.SkipReason,
            SkipCondition = settings.SkipCondition,
            IsExplicit = settings.IsExplicit,
            ExplicitReason = settings.ExplicitReason,
            Categories = settings.Categories,
            Tags = settings.Tags,
            RequiresTestOutput = settings.RequiresTestOutput,
            RequiresTestContext = settings.RequiresTestContext,
            TimeoutMs = settings.TimeoutMs,
            Retry = settings.Retry,
            Culture = settings.Culture,
            CustomDisplayNameTemplate = settings.CustomDisplayNameTemplate,
            DisplayNameFormatterType = settings.DisplayNameFormatterType,
            Priority = settings.Priority,
        };

    private static CombinedDataSourceDescriptor CreateCombined(
        TestCaseDescriptor settings,
        GeneratedTestClass target,
        TestMethodWithArgumentsDelegate invoke,
        Type[] parameterTypes,
        int? repeat,
        List<SourceDescription> sources) => new()
        {
            BaseId = settings.Id.Value,
            DisplayName = settings.DisplayName,
            TestClass = target.TestClass,
            MethodName = settings.MethodName,
            MethodMetadata = settings.MethodMetadata,
            TestClassFactory = settings.TestClassFactory,
            TestMethodWithArguments = invoke,
            ParameterSources = sources.ConvertAll(CreateParameterSource).ToArray(),
            RepeatCount = repeat,
            ParameterTypes = parameterTypes,
            Lifecycle = settings.Lifecycle,
            Parallel = settings.Parallel,
            Dependencies = settings.Dependencies,
            DependencyInfos = settings.DependencyInfos,
            IsSkipped = settings.IsSkipped,
            SkipReason = settings.SkipReason,
            SkipCondition = settings.SkipCondition,
            IsExplicit = settings.IsExplicit,
            ExplicitReason = settings.ExplicitReason,
            Categories = settings.Categories,
            Tags = settings.Tags,
            RequiresTestOutput = settings.RequiresTestOutput,
            RequiresTestContext = settings.RequiresTestContext,
            TimeoutMs = settings.TimeoutMs,
            Retry = settings.Retry,
            Culture = settings.Culture,
            CustomDisplayNameTemplate = settings.CustomDisplayNameTemplate,
            DisplayNameFormatterType = settings.DisplayNameFormatterType,
            Priority = settings.Priority,
        };

    private static ParameterDataSource CreateParameterSource(SourceDescription source)
    {
        if (source.Inline)
        {
            return new ParameterDataSource
            {
                ParameterIndex = source.Parameter,
                ParameterName = source.ParameterName!,
                Kind = ParameterDataSourceKind.Inline,
                InlineValues = (object?[]?)source.Read.Get(),
            };
        }

        return source.MemberName is { } memberName
            ? new ParameterDataSource
            {
                ParameterIndex = source.Parameter,
                ParameterName = source.ParameterName!,
                Kind = ParameterDataSourceKind.Member,
                MemberName = memberName,
                MemberType = source.Type,
                MemberProvider = source.Bound ? source.Read.Get : null,
            }
            : new ParameterDataSource
            {
                ParameterIndex = source.Parameter,
                ParameterName = source.ParameterName!,
                Kind = ParameterDataSourceKind.Class,
                ClassDataSourceType = source.Type,
                ClassDataSourceFactory = source.Read.Get,
                SharedType = source.Shared,
                SharedKey = source.SharedKey,
            };
    }

    public static TestMethodMetadata[] ReadMethods(ReadOnlySpan<byte> plan, int count)
    {
        ReadVersion(ref plan);
        var texts = new List<string>();
        var methods = new TestMethodMetadata[count];
        var added = 0;
        while (!plan.IsEmpty)
        {
            var line = Take(ref plan, '\n');
            var record = ReadRecord(ref line);
            if (record == TestPlanText.Text)
            {
                texts.Add(ReadText(line));
                continue;
            }

            if (record != TestPlanText.Method)
            {
                throw Unsupported(record.ToString());
            }

            var arity = ReadNumber(Take(ref line, '\t'));
            var lineNumber = ReadNumber(Take(ref line, '\t'));
            var file = Take(ref line, '\t');
            var returnType = texts[ReadNumber(Take(ref line, '\t'))];
            var parameters = line.IsEmpty ? [] : new string[line.Count((byte)'\t') + 1];
            for (var i = 0; i < parameters.Length; i++)
            {
                parameters[i] = texts[ReadNumber(Take(ref line, '\t'))];
            }

            methods[added++] = new TestMethodMetadata
            {
                MethodArity = arity,
                ReturnTypeFullName = returnType,
                ParameterTypeFullNames = parameters,
                FilePath = file.IsEmpty ? null : texts[ReadNumber(file)],
                LineNumber = lineNumber,
            };
        }

        return methods;
    }

    private static TestCaseDescriptor ReadMethod(
        ReadOnlySpan<byte> cells,
        string prefix,
        GeneratedTestClass target,
        TestClassFactoryDelegate factory,
        int method,
        TestMethodMetadata[]? methods,
        TestMethodDelegate? testMethod,
        out int? repeat)
    {
        repeat = null;
        var metadata = Take(ref cells, '\t');
        var name = ReadText(Take(ref cells, '\t'));
        var basic = new TestCaseDescriptor
        {
            Id = new(prefix + name),
            DisplayName = name,
            TestClass = target.TestClass,
            MethodName = name,
            MethodMetadata = metadata.IsEmpty ? null : methods![ReadNumber(metadata)],
            TestMethod = testMethod,
            TestClassFactory = factory,
            Lifecycle = target.Lifecycle,
        };
        return cells.IsEmpty ? basic : ReadSettings(cells, basic, target, method, out repeat);
    }

    private static SourceDescription ReadSource(ReadOnlySpan<byte> cells, GeneratedTestClass target)
    {
        var index = ReadNumber(Take(ref cells, '\t'));
        var source = new SourceDescription { Read = new Source(target, index) };
        var otherType = false;
        Span<char> keyBuffer = stackalloc char[MaxKeyLength];
        while (!cells.IsEmpty)
        {
            var keyLength = ReadSetting(ref cells, keyBuffer, out var value);
            var key = keyBuffer[..keyLength];
            switch (key)
            {
                case TestPlanText.MemberName:
                    source.MemberName = ReadText(value);
                    break;
                case TestPlanText.OtherType:
                    otherType = true;
                    break;
                case TestPlanText.Unbound:
                    source.Bound = false;
                    break;
                case TestPlanText.Async:
                    source.Async = true;
                    break;
                case TestPlanText.Deferred:
                    source.Deferred = true;
                    break;
                case TestPlanText.RowReader:
                    source.RowReader = true;
                    break;
                case TestPlanText.Shared:
                    source.Shared = (SharedType)ReadNumber(value);
                    break;
                case TestPlanText.SharedKey:
                    source.SharedKey = ReadText(value);
                    break;
                case TestPlanText.Parameter:
                    source.Parameter = ReadNumber(value);
                    break;
                case TestPlanText.ParameterName:
                    source.ParameterName = ReadText(value);
                    break;
                case TestPlanText.Inline:
                    source.Inline = true;
                    break;
                default:
                    throw Unsupported(key.ToString());
            }
        }

        source.Type = otherType ? target.GetSourceType(index) : target.TestClass;
        return source;
    }

    private static int ReadSetting(
        ref ReadOnlySpan<byte> cells, scoped Span<char> keyBuffer, out ReadOnlySpan<byte> value)
    {
        value = Take(ref cells, '\t');
        var name = Take(ref value, '=');
        return Encoding.UTF8.TryGetChars(name, keyBuffer, out var keyLength)
            ? keyLength
            : throw Unsupported(Encoding.UTF8.GetString(name));
    }

    private static TestCaseDescriptor ReadSettings(
        ReadOnlySpan<byte> cells,
        TestCaseDescriptor basic,
        GeneratedTestClass target,
        int method,
        out int? repeat)
    {
        repeat = null;
        bool noInstance = false, notInParallel = false, skipped = false, skipCondition = false, isExplicit = false, keyed = false;
        bool output = false, context = false, flaky = false, retryPolicy = false, formatter = false;
        string? parallelGroup = null, skipReason = null, explicitReason = null, flakyReason = null;
        string? culture = null, uiCulture = null, template = null;
        int? parallelLimit = null, timeout = null, retryCount = null;
        int retryDelay = 0, priority = 0;
        List<string>? constraintKeys = null, categories = null, tags = null;
        List<DependencyInfo>? dependencies = null;
        Span<char> keyBuffer = stackalloc char[MaxKeyLength];

        while (!cells.IsEmpty)
        {
            var keyLength = ReadSetting(ref cells, keyBuffer, out var value);
            var key = keyBuffer[..keyLength];
            switch (key)
            {
                case TestPlanText.NoInstance:
                    noInstance = true;
                    break;
                case TestPlanText.Repeat:
                    repeat = ReadNumber(value);
                    break;
                case TestPlanText.NotInParallel:
                    notInParallel = true;
                    break;
                case TestPlanText.ConstraintKey:
                    (constraintKeys ??= []).Add(ReadText(value));
                    break;
                case TestPlanText.ParallelGroup:
                    parallelGroup = ReadText(value);
                    break;
                case TestPlanText.ParallelLimit:
                    parallelLimit = ReadNumber(value);
                    break;
                case TestPlanText.DependsOn:
                    AddDependency(ReadText(value), proceedOnFailure: false);
                    break;
                case TestPlanText.DependsOnAnyOutcome:
                    AddDependency(ReadText(value), proceedOnFailure: true);
                    break;
                case TestPlanText.Skipped:
                    skipped = true;
                    break;
                case TestPlanText.SkipReason:
                    skipReason = ReadText(value);
                    break;
                case TestPlanText.SkipCondition:
                    skipCondition = true;
                    break;
                case TestPlanText.Explicit:
                    isExplicit = true;
                    break;
                case TestPlanText.ExplicitReason:
                    explicitReason = ReadText(value);
                    break;
                case TestPlanText.KeyedRow:
                    keyed = true;
                    break;
                case TestPlanText.Category:
                    (categories ??= []).Add(ReadText(value));
                    break;
                case TestPlanText.Tag:
                    (tags ??= []).Add(ReadText(value));
                    break;
                case TestPlanText.TestOutput:
                    output = true;
                    break;
                case TestPlanText.TestContext:
                    context = true;
                    break;
                case TestPlanText.TimeoutMs:
                    timeout = ReadNumber(value);
                    break;
                case TestPlanText.RetryCount:
                    retryCount = ReadNumber(value);
                    break;
                case TestPlanText.RetryDelayMs:
                    retryDelay = ReadNumber(value);
                    break;
                case TestPlanText.RetryPolicy:
                    retryPolicy = true;
                    break;
                case TestPlanText.Flaky:
                    flaky = true;
                    break;
                case TestPlanText.FlakyReason:
                    flakyReason = ReadText(value);
                    break;
                case TestPlanText.Culture:
                    culture = ReadText(value);
                    break;
                case TestPlanText.UICulture:
                    uiCulture = ReadText(value);
                    break;
                case TestPlanText.DisplayName:
                    template = ReadText(value);
                    break;
                case TestPlanText.DisplayNameFormatter:
                    formatter = true;
                    break;
                case TestPlanText.Priority:
                    priority = ReadNumber(value);
                    break;
                default:
                    throw Unsupported(key.ToString());
            }
        }

        return new TestCaseDescriptor(basic)
        {
            DisplayName = template ?? basic.DisplayName,
            TestClassFactory = noInstance ? _noInstance : basic.TestClassFactory,
            Parallel = notInParallel || constraintKeys is not null || parallelGroup is not null || parallelLimit is not null
                ? new ParallelInfo
                {
                    NotInParallel = notInParallel,
                    ConstraintKeys = constraintKeys?.ToArray() ?? [],
                    ParallelGroup = parallelGroup,
                    ParallelLimit = parallelLimit,
                }
                : basic.Parallel,
            Dependencies = dependencies?.ConvertAll(static dependency => dependency.DependsOnId).ToArray() ?? [],
            DependencyInfos = dependencies?.ToArray() ?? [],
            IsSkipped = skipped,
            SkipReason = skipReason,
            SkipCondition = skipCondition ? target.GetSkipCondition(method) : null,
            IsExplicit = isExplicit,
            ExplicitReason = explicitReason,
            IsKeyedRow = keyed,
            Categories = categories?.ToArray() ?? [],
            Tags = tags?.ToArray() ?? [],
            RequiresTestOutput = output,
            RequiresTestContext = context,
            TimeoutMs = timeout,
            Retry = retryCount is not null || retryDelay != 0 || retryPolicy || flaky || flakyReason is not null
                ? new RetryInfo
                {
                    Count = retryCount,
                    DelayMs = retryDelay,
                    PolicyFactory = retryPolicy ? target.GetRetryPolicyFactory(method) : null,
                    IsFlaky = flaky,
                    FlakyReason = flakyReason,
                }
                : basic.Retry,
            Culture = culture is not null || uiCulture is not null
                ? new TestCultureInfo { CultureName = culture, UICultureName = uiCulture }
                : basic.Culture,
            CustomDisplayNameTemplate = template,
            DisplayNameFormatterType = formatter ? target.GetDisplayNameFormatter(method) : null,
            Priority = priority,
        };

        void AddDependency(string id, bool proceedOnFailure) =>
            (dependencies ??= []).Add(new DependencyInfo { DependsOnId = new(id), ProceedOnFailure = proceedOnFailure });
    }

    private static void ReadVersion(ref ReadOnlySpan<byte> plan)
    {
        var version = Encoding.UTF8.GetString(Take(ref plan, '\n'));
        if (version != TestPlanText.Version)
        {
            throw Unsupported("version " + version);
        }
    }

    private static char ReadRecord(ref ReadOnlySpan<byte> line)
    {
        var record = Take(ref line, '\t');
        return record.Length == 1 ? (char)record[0] : throw Unsupported(Encoding.UTF8.GetString(record));
    }

    private static InvalidOperationException Unsupported(string item) => new(
        $"This version of NextUnit.Core cannot read '{item}' in the generated test plan. " +
        "Use NextUnit.Core from the same release as the source generator, then rebuild the test project.");

    private static ReadOnlySpan<byte> Take(ref ReadOnlySpan<byte> rest, char separator)
    {
        var end = rest.IndexOf((byte)separator);
        var taken = end < 0 ? rest : rest[..end];
        rest = end < 0 ? default : rest[(end + 1)..];
        return taken;
    }

    private static string ReadText(ReadOnlySpan<byte> value)
    {
        var text = Encoding.UTF8.GetString(value);
        return value.Contains((byte)'\\') ? TestPlanText.Unescape(text) : text;
    }

    private static int ReadNumber(ReadOnlySpan<byte> value) => int.Parse(value, CultureInfo.InvariantCulture);

    private sealed class Call(GeneratedTestClass target, int index)
    {
        public Task InvokeAsync(object instance, CancellationToken cancellationToken) =>
            target.InvokeAsync(index, instance, cancellationToken);

        public Task InvokeAsync(object instance, object?[] arguments, CancellationToken cancellationToken) =>
            target.InvokeAsync(index, instance, arguments, cancellationToken);
    }

    private sealed class Source(GeneratedTestClass target, int index)
    {
        public object? Get() => target.GetSource(index);

        public IAsyncEnumerable<object?> GetAsync(CancellationToken cancellationToken) =>
            target.GetAsyncSource(index, cancellationToken);

        public IEnumerable<object?>? ReadRows(object source) => target.ReadRows(index, source);
    }

    private struct SourceDescription()
    {
        public required Source Read { get; init; }
        public string? MemberName { get; set; }

        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | GeneratedTestClass.DataSourceMembers)]
        public Type Type { get; set; } = typeof(object);

        public bool Bound { get; set; } = true;
        public bool Async { get; set; }
        public bool Deferred { get; set; }
        public bool RowReader { get; set; }
        public SharedType Shared { get; set; }
        public string? SharedKey { get; set; }
        public int Parameter { get; set; }
        public string? ParameterName { get; set; }
        public bool Inline { get; set; }
    }
}
