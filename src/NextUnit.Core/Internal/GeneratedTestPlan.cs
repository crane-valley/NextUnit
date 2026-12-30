using System.ComponentModel;
using System.Globalization;
using System.Text;
using NextUnit.Shared;

namespace NextUnit.Internal;

[EditorBrowsable(EditorBrowsableState.Never)]
public static class GeneratedTestPlan
{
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
                    var metadata = Take(ref line, '\t');
                    var name = ReadText(Take(ref line, '\t'));
                    id = prefix + name;
                    repeat = null;
                    var basic = new TestCaseDescriptor
                    {
                        Id = new(id),
                        DisplayName = name,
                        TestClass = target.TestClass,
                        MethodName = name,
                        MethodMetadata = metadata.IsEmpty ? null : methods![ReadNumber(metadata)],
                        TestMethod = record == TestPlanText.Test ? new Call(target, call).InvokeAsync : null,
                        TestClassFactory = factory,
                        Lifecycle = target.Lifecycle,
                    };
                    current = line.IsEmpty ? basic : ReadSettings(line, basic, target, method, out repeat);
                    method++;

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

    private static TestCaseDescriptor ReadSettings(
        ReadOnlySpan<byte> cells,
        TestCaseDescriptor basic,
        GeneratedTestClass target,
        int method,
        out int? repeat)
    {
        repeat = null;
        bool noInstance = false, notInParallel = false, skipped = false, isExplicit = false, keyed = false;
        bool output = false, context = false, flaky = false, retryPolicy = false, formatter = false;
        string? parallelGroup = null, skipReason = null, explicitReason = null, flakyReason = null;
        string? culture = null, uiCulture = null, template = null;
        int? parallelLimit = null, timeout = null, retryCount = null;
        int retryDelay = 0, priority = 0;
        List<string>? constraintKeys = null, categories = null, tags = null;
        List<DependencyInfo>? dependencies = null;
        Span<char> keyBuffer = stackalloc char[32];

        while (!cells.IsEmpty)
        {
            var value = Take(ref cells, '\t');
            var name = Take(ref value, '=');
            if (!Encoding.UTF8.TryGetChars(name, keyBuffer, out var keyLength))
            {
                throw Unsupported(Encoding.UTF8.GetString(name));
            }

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
    }
}
