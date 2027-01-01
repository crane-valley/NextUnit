using System.Globalization;
using System.Text;
using NextUnit.Generator.Builders;
using NextUnit.Generator.Formatters;
using NextUnit.Generator.Models;
using NextUnit.Shared;
using SourceCode = (string? Type, string? Provider, string? AsyncProvider, string? RowReader);

namespace NextUnit.Generator.Emitters;

internal sealed class TestPlanEmitter(string prefix = "")
{
    private const int ChunkSize = 128;
    private const string TestClassType = "global::NextUnit.Internal.GeneratedTestClass";
    private const string MemberTypes = "global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes";
    private const string SourceTypeMembers =
        $"{MemberTypes}.PublicParameterlessConstructor | {MemberTypes}.PublicMethods | {MemberTypes}.NonPublicMethods | " +
        $"{MemberTypes}.PublicProperties | {MemberTypes}.NonPublicProperties | {MemberTypes}.PublicFields | {MemberTypes}.NonPublicFields";

    private readonly List<string> _lines = [TestPlanText.Version];
    private readonly List<TestClassCalls> _classes = [];
    private readonly List<string> _parameterTypes = [];
    private TestMethodDescriptor? _rowMethod;

    public void Add(StaticCase testCase)
    {
        var test = testCase.Test;
        var target = ClassFor(test, testCase.LifecycleMethods);
        if (testCase.Arguments is not { } row)
        {
            AddMethod(TestPlanText.Test, target, test);
        }
        else
        {
            if (!ReferenceEquals(test, _rowMethod))
            {
                AddMethod(TestPlanText.Method, target, test);
                _rowMethod = test;
            }

            var suffix = testCase.Id.Substring(test.Id.Length);
            _lines.Add($"{TestPlanText.Row}\t{TestPlanText.Escape(suffix)}\t{TestPlanText.Escape(testCase.DisplayName)}");
            target.Arguments.Add((target.Calls.Count, ArgumentFormatter.BuildArgumentsLiteral(row)));
        }

        target.Calls.Add(CodeBuilder.BuildStaticTestStatements(test, testCase.Arguments));
    }

    public void AddSources(char record, TestMethodDescriptor test, TestLifecycleMethods lifecycleMethods)
    {
        var target = ClassFor(test, lifecycleMethods);
        var types = CodeBuilder.BuildParameterTypesLiteral(test.Parameters);
        AddMethod(record, target, test, IndexOf(_parameterTypes, types).ToString(CultureInfo.InvariantCulture));
        target.Calls.Add(CodeBuilder.BuildRuntimeTestStatements(test));

        foreach (var source in test.TestDataSources.Where(_ => record == TestPlanText.TestData))
        {
            var asyncProvider = CodeBuilder.BuildAsyncTestDataSourceExpression(source, test.FullyQualifiedTypeName);
            var provider = CodeBuilder.BuildTestDataSourceExpression(source, test.FullyQualifiedTypeName);
            AddSource(target, (source.MemberTypeName, provider, asyncProvider, null),
                (TestPlanText.MemberName, source.MemberName),
                (TestPlanText.Deferred, source.DeferredEnumeration ? "" : null));
        }

        foreach (var source in test.ClassDataSources.Where(_ => record == TestPlanText.ClassData))
        {
            AddSource(target, (source.TypeName, NewSource(source.TypeName), null, CodeBuilder.BuildRowReaderExpression(source.RowTypeName)),
                (TestPlanText.Shared, SharedNumber(source.SharedType)),
                (TestPlanText.SharedKey, source.Key));
        }

        foreach (var source in test.CombinedParameterSources.Where(_ => record == TestPlanText.Combined))
        {
            SourceCode code = source.Kind switch
            {
                ParameterDataSourceKind.Inline => (null, ArgumentFormatter.BuildArgumentsLiteral(source.InlineValues), null, null),
                ParameterDataSourceKind.Member => (
                    source.MemberTypeName, CodeBuilder.BuildParameterSourceExpression(source, test.FullyQualifiedTypeName), null, null),
                _ => (source.ClassTypeName, NewSource(source.ClassTypeName!), null, null),
            };
            AddSource(target, code,
                (TestPlanText.Parameter, source.ParameterIndex.ToString(CultureInfo.InvariantCulture)),
                (TestPlanText.ParameterName, source.ParameterName),
                (TestPlanText.Inline, source.Kind == ParameterDataSourceKind.Inline ? "" : null),
                (TestPlanText.MemberName, source.MemberName),
                (TestPlanText.Shared, SharedNumber(source.SharedType)),
                (TestPlanText.SharedKey, source.SharedKey));
        }

        // Without the cast, a conversion operator between two source types would run in the switch expression.
        static string NewSource(string typeName) => $"(object)new {typeName}()";

        static string? SharedNumber(int shared) => shared == 0 ? null : shared.ToString(CultureInfo.InvariantCulture);
    }

    private void AddSource(TestClassCalls target, SourceCode code, params (string Key, string? Value)[] settings)
    {
        var line = new StringBuilder();
        line.Append(TestPlanText.Source).Append('\t').Append(IndexOf(target.Sources, code).ToString(CultureInfo.InvariantCulture));
        Setting(TestPlanText.OtherType, code.Type is null ? null : "");
        Setting(TestPlanText.Unbound, code.Provider is null && code.AsyncProvider is null ? "" : null);
        Setting(TestPlanText.Async, code.AsyncProvider is null ? null : "");
        Setting(TestPlanText.RowReader, code.RowReader is null ? null : "");
        foreach (var (key, value) in settings)
        {
            Setting(key, value);
        }

        _lines.Add(line.ToString());

        void Setting(string key, string? value)
        {
            if (value is not null)
            {
                line.Append('\t').Append(key).Append(value.Length == 0 ? "" : "=").Append(TestPlanText.Escape(value));
            }
        }
    }

    private static int IndexOf<T>(List<T> items, T item)
    {
        var index = items.IndexOf(item);
        if (index < 0)
        {
            index = items.Count;
            items.Add(item);
        }

        return index;
    }

    private TestClassCalls ClassFor(TestMethodDescriptor test, TestLifecycleMethods lifecycleMethods)
    {
        if (_classes.Count == 0 ||
            _classes[_classes.Count - 1] is var last &&
            (last.Test.FullyQualifiedTypeName != test.FullyQualifiedTypeName || last.Calls.Count == ChunkSize))
        {
            _classes.Add(new TestClassCalls(test, lifecycleMethods));
            _rowMethod = null;
            var prefix = test.Id.Substring(0, test.Id.Length - test.MethodName.Length - 1);
            _lines.Add($"{TestPlanText.Class}\t{TestPlanText.Escape(prefix)}");
        }

        return _classes[_classes.Count - 1];
    }

    private void AddMethod(char record, TestClassCalls target, TestMethodDescriptor test, string? parameterTypes = null)
    {
        var line = new StringBuilder();
        line.Append(record);
        if (parameterTypes is not null)
        {
            line.Append('\t').Append(parameterTypes);
        }

        line.Append('\t').Append(test.MetadataIndex?.ToString(CultureInfo.InvariantCulture))
            .Append('\t').Append(TestPlanText.Escape(test.MethodName));

        var requiresInstance = TestCaseEmitter.RequiresInstance(test, target.LifecycleMethods);
        target.RequiresInstance |= requiresInstance;
        Flag(TestPlanText.NoInstance, !requiresInstance);
        Number(TestPlanText.Repeat, test.RepeatCount);

        Flag(TestPlanText.NotInParallel, test.NotInParallel);
        Texts(TestPlanText.ConstraintKey, test.ConstraintKeys);
        Text(TestPlanText.ParallelGroup, test.ParallelGroup);
        Number(TestPlanText.ParallelLimit, test.ParallelLimit);

        for (var i = 0; i < test.DependencyInfos.Length; i++)
        {
            var dependency = test.DependencyInfos[i];
            Text(dependency.ProceedOnFailure ? TestPlanText.DependsOnAnyOutcome : TestPlanText.DependsOn, dependency.DependsOnId);
        }

        Flag(TestPlanText.Skipped, test.IsSkipped);
        Text(TestPlanText.SkipReason, test.SkipReason);
        if (test.SkipCondition is { } condition)
        {
            Flag(TestPlanText.SkipCondition, true);
            target.SkipConditions.Add((target.MethodCount, $"static () => {condition}"));
        }

        Flag(TestPlanText.Explicit, test.IsExplicit);
        Text(TestPlanText.ExplicitReason, test.ExplicitReason);
        Flag(TestPlanText.KeyedRow, test.HasKeyedData);
        Texts(TestPlanText.Category, test.Categories);
        Texts(TestPlanText.Tag, test.Tags);
        Flag(TestPlanText.TestOutput, test.RequiresTestOutput);
        Flag(TestPlanText.TestContext, test.RequiresTestContext);
        Number(TestPlanText.TimeoutMs, test.TimeoutMs);

        Number(TestPlanText.RetryCount, test.RetryCount);
        Number(TestPlanText.RetryDelayMs, test.RetryDelayMs == 0 ? null : test.RetryDelayMs);
        if (test.RetryPolicyTypeName is { Length: > 0 } policy)
        {
            Flag(TestPlanText.RetryPolicy, true);
            target.RetryPolicies.Add((target.MethodCount, $"static () => new {policy}()"));
        }

        Flag(TestPlanText.Flaky, test.IsFlaky);
        Text(TestPlanText.FlakyReason, test.FlakyReason);
        Text(TestPlanText.Culture, test.CultureName);
        Text(TestPlanText.UICulture, test.UICultureName);
        Text(TestPlanText.DisplayName, test.CustomDisplayName);
        if (test.DisplayNameFormatterType is { } formatter)
        {
            Flag(TestPlanText.DisplayNameFormatter, true);
            target.DisplayNameFormatters.Add((target.MethodCount, $"typeof({formatter})"));
        }

        Number(TestPlanText.Priority, test.Priority == 0 ? null : test.Priority);
        target.MethodCount++;
        _lines.Add(line.ToString());

        void Flag(string key, bool value)
        {
            if (value)
            {
                line.Append('\t').Append(key);
            }
        }

        void Number(string key, int? value) => Text(key, value?.ToString(CultureInfo.InvariantCulture));

        void Text(string key, string? value)
        {
            if (value is not null)
            {
                line.Append('\t').Append(key).Append('=').Append(TestPlanText.Escape(value));
            }
        }

        void Texts(string key, EquatableArray<string> values)
        {
            for (var i = 0; i < values.Length; i++)
            {
                Text(key, values[i]);
            }
        }
    }

    public void Emit(CodeWriter writer, long count)
    {
        var methods = _classes[0].Test.MetadataIndex is null ? "null" : "GeneratedTestMetadata.Methods";
        writer.WriteLine($"public static global::System.Collections.Generic.IReadOnlyList<{StaticCaseLayout.Item}> TestCases {{ get; }} =");
        writer.Indent();
        writer.WriteLine($"global::NextUnit.Internal.GeneratedTestPlan.ReadCases(Plan, {count.ToString(CultureInfo.InvariantCulture)}, CreateClass, {methods});");
        writer.Unindent();
        writer.WriteLine();
        EmitPlan(writer);
    }

    public void EmitSources(CodeWriter writer)
    {
        var methods = _classes[0].Test.MetadataIndex is null ? "null" : "GeneratedTestMetadata.Methods";
        writer.WriteLine("private static global::NextUnit.Internal.GeneratedTestSources Sources { get; } =");
        writer.Indent();
        writer.WriteLine("global::NextUnit.Internal.GeneratedTestPlan.ReadSources(");
        writer.Indent();
        writer.WriteLine($"{prefix}Plan, Create{prefix}Class,");
        writer.WriteLine($"new global::System.Type[][] {{ {string.Join(", ", _parameterTypes)} }}, {methods});");
        writer.Unindent();
        writer.Unindent();
        writer.WriteLine();
        EmitPlan(writer);
    }

    private void EmitPlan(CodeWriter writer)
    {
        writer.WriteLine($"private static global::System.ReadOnlySpan<byte> {prefix}Plan =>");
        writer.Indent();
        EmitText(writer, _lines);
        writer.Unindent();
        writer.WriteLine();
        EmitClassFactory(writer);
        for (var i = 0; i < _classes.Count; i++)
        {
            EmitClass(writer, i, _classes[i]);
        }
    }

    public static void EmitText(CodeWriter writer, List<string> lines)
    {
        var quotes = 2;
        foreach (var line in lines)
        {
            var run = 0;
            foreach (var c in line)
            {
                run = c == '"' ? run + 1 : 0;
                quotes = Math.Max(quotes, run);
            }
        }

        var delimiter = new string('"', quotes + 1);
        writer.WriteLine(delimiter);
        foreach (var line in lines)
        {
            writer.WriteLine(line);
        }

        writer.WriteLine($"{delimiter}u8;");
    }

    private void EmitClassFactory(CodeWriter writer)
    {
        if (_classes.Count <= ChunkSize)
        {
            EmitSwitch(string.Empty, "index", 0, _classes.Count, i => $"new {prefix}Class{i}()");
            return;
        }

        var chunks = (_classes.Count + ChunkSize - 1) / ChunkSize;
        EmitSwitch(string.Empty, $"(index / {ChunkSize})", 0, chunks, i => $"Create{prefix}Class{i}(index)");
        for (var i = 0; i < chunks; i++)
        {
            var start = i * ChunkSize;
            EmitSwitch(
                i.ToString(CultureInfo.InvariantCulture), "index",
                start, Math.Min(start + ChunkSize, _classes.Count), item => $"new {prefix}Class{item}()");
        }

        void EmitSwitch(string suffix, string value, int start, int end, Func<int, string> select)
        {
            writer.WriteLine($"private static {TestClassType} Create{prefix}Class{suffix}(int index) => {value} switch");
            EmitArms(writer, Enumerable.Range(start, end - start).Select(i => (i, select(i))), "index");
        }
    }

    private void EmitClass(CodeWriter writer, int number, TestClassCalls calls)
    {
        var test = calls.Test;
        writer.WriteLine($"private sealed class {prefix}Class{number}() : {TestClassType}(typeof({test.FullyQualifiedTypeName}))");
        writer.WriteLine("{");
        writer.Indent();
        if (calls.LifecycleMethods.BaseToDerived.Count != 0)
        {
            writer.Write("public override global::NextUnit.Internal.LifecycleInfo Lifecycle { get; } = ");
            LifecycleEmitter.EmitInitializer(writer, test, calls.LifecycleMethods);
            writer.WriteLine(";");
            writer.WriteLine();
        }

        if (calls.RequiresInstance)
        {
            writer.WriteLine("public override object CreateInstance(global::NextUnit.Core.ITestOutput output, global::NextUnit.Core.ITestContext context) =>");
            writer.Indent();
            writer.WriteLine($"{CodeBuilder.BuildInstanceExpression(test.FullyQualifiedTypeName, test.ConstructorKind)};");
            writer.Unindent();
            writer.WriteLine();
        }

        var rowArguments = calls.Sources.Count == 0 ? "" : "object?[] arguments, ";
        writer.WriteLine($"public override global::System.Threading.Tasks.Task InvokeAsync(int call, object instance, {rowArguments}global::System.Threading.CancellationToken ct)");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("switch (call)");
        writer.WriteLine("{");
        writer.Indent();
        for (var i = 0; i < calls.Calls.Count; i++)
        {
            writer.WriteLine($"case {i}: {{ {calls.Calls[i]} }}");
        }

        writer.WriteLine("default: throw new global::System.ArgumentOutOfRangeException(nameof(call));");
        writer.Unindent();
        writer.WriteLine("}");
        writer.Unindent();
        writer.WriteLine("}");

        EmitOverride("object?[] GetArguments(int call) => call switch", calls.Arguments, "call");
        EmitOverride("global::NextUnit.Internal.RetryPolicyFactoryDelegate? GetRetryPolicyFactory(int method) => method switch", calls.RetryPolicies, "method");
        EmitOverride("global::System.Func<string?>? GetSkipCondition(int method) => method switch", calls.SkipConditions, "method");
        EmitOverride(
            "global::System.Type? GetDisplayNameFormatter(int method) => method switch", calls.DisplayNameFormatters, "method",
            "[return: global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]");

        EmitOverride("object? GetSource(int index) => index switch", SourceArms(static source => source.Provider), "index");
        EmitOverride(
            "global::System.Collections.Generic.IAsyncEnumerable<object?> GetAsyncSource(int index, global::System.Threading.CancellationToken ct) => index switch",
            SourceArms(static source => source.AsyncProvider), "index");
        EmitOverride(
            "global::System.Collections.Generic.IEnumerable<object?>? ReadRows(int index, object source) => index switch",
            SourceArms(static source => source.RowReader), "index");
        EmitOverride(
            "global::System.Type GetSourceType(int index) => index switch",
            SourceArms(static source => source.Type is null ? null : $"typeof({source.Type})"), "index",
            $"[return: global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers({SourceTypeMembers})]");

        writer.Unindent();
        writer.WriteLine("}");
        writer.WriteLine();

        List<(int, string)> SourceArms(Func<SourceCode, string?> select) => calls.Sources
            .Select((source, index) => (index, select(source)!))
            .Where(static arm => arm.Item2 is not null)
            .ToList();

        void EmitOverride(string signature, List<(int, string)> arms, string parameter, string? attribute = null)
        {
            if (arms.Count == 0)
            {
                return;
            }

            writer.WriteLine();
            if (attribute is not null)
            {
                writer.WriteLine(attribute);
            }

            writer.WriteLine($"public override {signature}");
            EmitArms(writer, arms, parameter, blankLine: false);
        }
    }

    private static void EmitArms(
        CodeWriter writer, IEnumerable<(int Number, string Value)> arms, string parameter, bool blankLine = true)
    {
        writer.WriteLine("{");
        writer.Indent();
        foreach (var (number, value) in arms)
        {
            writer.WriteLine($"{number.ToString(CultureInfo.InvariantCulture)} => {value},");
        }

        writer.WriteLine($"_ => throw new global::System.ArgumentOutOfRangeException(nameof({parameter})),");
        writer.Unindent();
        writer.WriteLine("};");
        if (blankLine)
        {
            writer.WriteLine();
        }
    }

    private sealed class TestClassCalls(TestMethodDescriptor test, TestLifecycleMethods lifecycleMethods)
    {
        public TestMethodDescriptor Test { get; } = test;
        public TestLifecycleMethods LifecycleMethods { get; } = lifecycleMethods;
        public List<string> Calls { get; } = [];
        public List<(int, string)> Arguments { get; } = [];
        public List<SourceCode> Sources { get; } = [];
        public List<(int, string)> RetryPolicies { get; } = [];
        public List<(int, string)> SkipConditions { get; } = [];
        public List<(int, string)> DisplayNameFormatters { get; } = [];
        public int MethodCount { get; set; }
        public bool RequiresInstance { get; set; }
    }
}
