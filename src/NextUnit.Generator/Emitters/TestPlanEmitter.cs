using System.Globalization;
using System.Text;
using NextUnit.Generator.Builders;
using NextUnit.Generator.Formatters;
using NextUnit.Generator.Models;
using NextUnit.Shared;

namespace NextUnit.Generator.Emitters;

internal sealed class TestPlanEmitter
{
    private const int ChunkSize = 128;
    private const string TestClassType = "global::NextUnit.Internal.GeneratedTestClass";

    private readonly List<string> _lines = [TestPlanText.Version];
    private readonly List<TestClassCalls> _classes = [];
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

    private void AddMethod(char record, TestClassCalls target, TestMethodDescriptor test)
    {
        var line = new StringBuilder();
        line.Append(record)
            .Append('\t').Append(test.MetadataIndex?.ToString(CultureInfo.InvariantCulture))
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
        writer.WriteLine("private static global::System.ReadOnlySpan<byte> Plan =>");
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
            EmitSwitch(string.Empty, "index", 0, _classes.Count, static i => $"new Class{i}()");
            return;
        }

        var chunks = (_classes.Count + ChunkSize - 1) / ChunkSize;
        EmitSwitch(string.Empty, $"(index / {ChunkSize})", 0, chunks, static i => $"CreateClass{i}(index)");
        for (var i = 0; i < chunks; i++)
        {
            var start = i * ChunkSize;
            EmitSwitch(
                i.ToString(CultureInfo.InvariantCulture), "index",
                start, Math.Min(start + ChunkSize, _classes.Count), static item => $"new Class{item}()");
        }

        void EmitSwitch(string suffix, string value, int start, int end, Func<int, string> select)
        {
            writer.WriteLine($"private static {TestClassType} CreateClass{suffix}(int index) => {value} switch");
            EmitArms(writer, Enumerable.Range(start, end - start).Select(i => (i, select(i))), "index");
        }
    }

    private static void EmitClass(CodeWriter writer, int number, TestClassCalls calls)
    {
        var test = calls.Test;
        writer.WriteLine($"private sealed class Class{number}() : {TestClassType}(typeof({test.FullyQualifiedTypeName}))");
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

        writer.WriteLine("public override global::System.Threading.Tasks.Task InvokeAsync(int call, object instance, global::System.Threading.CancellationToken ct)");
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
        EmitOverride(
            "global::System.Type? GetDisplayNameFormatter(int method) => method switch", calls.DisplayNameFormatters, "method",
            "[return: global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]");

        writer.Unindent();
        writer.WriteLine("}");
        writer.WriteLine();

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
        public List<(int, string)> RetryPolicies { get; } = [];
        public List<(int, string)> DisplayNameFormatters { get; } = [];
        public int MethodCount { get; set; }
        public bool RequiresInstance { get; set; }
    }
}
