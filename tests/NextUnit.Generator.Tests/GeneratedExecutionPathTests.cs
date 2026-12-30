using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Testing.Platform.Builder;

namespace NextUnit.Generator.Tests;

public sealed class GeneratedExecutionPathTests
{
    [Fact]
    public void Generator_EmitsDirectFactoryProviderAndInvoker()
    {
        const string source = """
            using System.Collections.Generic;
            using NextUnit;
            using NextUnit.Core;

            public sealed class DataTests
            {
                public DataTests(ITestOutput output)
                {
                }

                public static IEnumerable<object?[]> Rows()
                {
                    yield return new object?[] { 42 };
                }

                [Test]
                [TestData(nameof(Rows))]
                public void Run(int value)
                {
                }

                [Test]
                public static void StaticRun()
                {
                }
            }
            """;

        var (generatedRegistry, outputCompilation) = RunGenerator(source);
        var cancellationToken = TestContext.Current.CancellationToken;

        Xunit.Assert.Contains("TestClassFactory = static (output, context) => new global::DataTests(output)", generatedRegistry);
        Xunit.Assert.Contains("DataSourceProvider = static () => (object?)global::DataTests.Rows()", generatedRegistry);
        Xunit.Assert.Contains("TestMethodWithArguments = static (instance, arguments, ct)", generatedRegistry);
        Xunit.Assert.Contains("case 0: { global::DataTests.StaticRun(); return ", generatedRegistry);
        Xunit.Assert.DoesNotContain("CreateInstance(", generatedRegistry);
        Xunit.Assert.DoesNotContain("GetMethod", generatedRegistry, StringComparison.Ordinal);
        Xunit.Assert.DoesNotContain("MethodInfo.Invoke", generatedRegistry, StringComparison.Ordinal);
        Xunit.Assert.DoesNotContain("InvokeTestMethodAsync", generatedRegistry, StringComparison.Ordinal);
        Xunit.Assert.DoesNotContain(
            outputCompilation.GetDiagnostics(cancellationToken),
            static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void Generator_ValueTaskMethodsAndLifecycle_EmitAsTaskAndCompile()
    {
        const string source = """
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using NextUnit;

            public sealed class ValueTaskTests
            {
                public static IEnumerable<object?[]> Rows()
                {
                    yield return new object?[] { 1 };
                }

                [Test]
                public ValueTask SyncValueTask() => default;

                [Test]
                public async ValueTask AsyncValueTask()
                {
                    await Task.Yield();
                }

                [Test]
                public ValueTask<int> SyncGenericValueTask() => new(42);

                [Test]
                public async ValueTask<int> AsyncGenericValueTask()
                {
                    await Task.Yield();
                    return 42;
                }

                [Test]
                [Arguments(1)]
                public ValueTask InlineValueTask(int value) => default;

                [Test]
                [TestData(nameof(Rows))]
                public ValueTask RuntimeValueTask(double value) => default;

                [Before(LifecycleScope.Test)]
                public ValueTask Setup() => default;
            }
            """;

        var (generatedRegistry, outputCompilation) = RunGenerator(source);
        var cancellationToken = TestContext.Current.CancellationToken;

        Xunit.Assert.Contains("((global::ValueTaskTests)instance).SyncValueTask().AsTask()", generatedRegistry);
        Xunit.Assert.Contains("((global::ValueTaskTests)instance).AsyncValueTask().AsTask()", generatedRegistry);
        Xunit.Assert.Contains("((global::ValueTaskTests)instance).SyncGenericValueTask().AsTask()", generatedRegistry);
        Xunit.Assert.Contains("((global::ValueTaskTests)instance).AsyncGenericValueTask().AsTask()", generatedRegistry);
        Xunit.Assert.Contains("((global::ValueTaskTests)instance).InlineValueTask(1).AsTask()", generatedRegistry);
        Xunit.Assert.Contains("((global::ValueTaskTests)instance).Setup().AsTask()", generatedRegistry);
        Xunit.Assert.Contains(
            "global::NextUnit.Internal.ArgumentConverter.Convert<double>(arguments[0], \"value\", \"RuntimeValueTask\")",
            generatedRegistry);
        Xunit.Assert.Contains("((global::ValueTaskTests)instance).RuntimeValueTask(", generatedRegistry);
        Xunit.Assert.Contains(".AsTask()", generatedRegistry);
        Xunit.Assert.DoesNotContain(
            outputCompilation.GetDiagnostics(cancellationToken),
            static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void Generator_TaskDerivedReturnType_EmitsInvocationAndCompiles()
    {
        const string source = """
            using System.Threading.Tasks;
            using NextUnit;

            public sealed class CustomTask : Task
            {
                public CustomTask() : base(() => { })
                {
                }
            }

            public sealed class DerivedTaskTests
            {
                [Test]
                public CustomTask DerivedTaskTest() => new();
            }
            """;

        var (generatedRegistry, outputCompilation) = RunGenerator(source);
        var cancellationToken = TestContext.Current.CancellationToken;

        Xunit.Assert.Contains(
            "((global::DerivedTaskTests)instance).DerivedTaskTest()",
            generatedRegistry);
        Xunit.Assert.DoesNotContain("Task.FromException", generatedRegistry, StringComparison.Ordinal);
        Xunit.Assert.DoesNotContain(
            outputCompilation.GetDiagnostics(cancellationToken),
            static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void Generator_NestedTasks_EmitFailingDelegatesEvenWithoutAnalyzers()
    {
        const string source = """
            using System.Threading.Tasks;
            using NextUnit;

            public sealed class Nested
            {
                [Before(LifecycleScope.Test)]
                public Task<Task> Setup() => Task.FromResult(Task.CompletedTask);

                [Test]
                public ValueTask<Task> Run() => new ValueTask<Task>(Task.CompletedTask);
            }
            """;

        var (registry, compilation) = RunGenerator(source);
        Xunit.Assert.Contains("Method 'global::Nested.Setup' has an unsupported return type.", registry);
        Xunit.Assert.Contains("Method 'global::Nested.Run' has an unsupported return type.", registry);
        Xunit.Assert.DoesNotContain(compilation.GetDiagnostics(TestContext.Current.CancellationToken),
            static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void Generator_AsyncVoidLifecycle_EmitsUnsupportedDelegate()
    {
        const string source = """
            using System.Threading.Tasks;
            using NextUnit;

            public sealed class AsyncVoidLifecycleTests
            {
                [Before(LifecycleScope.Test)]
                public async void Setup()
                {
                    await Task.Yield();
                }

                [Test]
                public void Run()
                {
                }
            }
            """;

        var (generatedRegistry, outputCompilation) = RunGenerator(source);
        var cancellationToken = TestContext.Current.CancellationToken;

        Xunit.Assert.Contains("Task.FromException", generatedRegistry);
        Xunit.Assert.Contains(
            "Method 'global::AsyncVoidLifecycleTests.Setup' has an unsupported return type.",
            generatedRegistry);
        Xunit.Assert.DoesNotContain(
            outputCompilation.GetDiagnostics(cancellationToken),
            static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void Generator_NamespaceIdenticalImpostorReturnTypes_EmitUnsupportedDelegates()
    {
        const string source = """
            extern alias FakeTasks;
            using NextUnit;

            public sealed class ImpostorTaskTests
            {
                [Test]
                public FakeTasks::System.Threading.Tasks.Task ImpostorTaskTest() => new();

                [Test]
                public FakeTasks::System.Threading.Tasks.ValueTask ImpostorValueTaskTest() => new();
            }
            """;

        var fakeTasksReference = CreateFakeTasksReference();
        var (generatedRegistry, outputCompilation) = RunGenerator(
            source,
            [fakeTasksReference]);
        var cancellationToken = TestContext.Current.CancellationToken;

        Xunit.Assert.Contains(
            "Method 'global::ImpostorTaskTests.ImpostorTaskTest' has an unsupported return type.",
            generatedRegistry);
        Xunit.Assert.Contains(
            "Method 'global::ImpostorTaskTests.ImpostorValueTaskTest' has an unsupported return type.",
            generatedRegistry);
        Xunit.Assert.DoesNotContain(".AsTask()", generatedRegistry, StringComparison.Ordinal);
        Xunit.Assert.DoesNotContain(
            outputCompilation.GetDiagnostics(cancellationToken),
            static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void Generator_EmitsCompilableSpecialFloatingPointArguments()
    {
        const string source = """
            using NextUnit;

            public sealed class FloatingPointTests
            {
                [Test]
                [Arguments(float.NaN)]
                [Arguments(float.PositiveInfinity)]
                [Arguments(float.NegativeInfinity)]
                public void FloatTest(float value)
                {
                }

                [Test]
                [Arguments(double.NaN)]
                [Arguments(double.PositiveInfinity)]
                [Arguments(double.NegativeInfinity)]
                public void DoubleTest(double value)
                {
                }
            }
            """;

        var (generatedRegistry, outputCompilation) = RunGenerator(source);
        var cancellationToken = TestContext.Current.CancellationToken;

        Xunit.Assert.Contains("global::System.Single.NaN", generatedRegistry);
        Xunit.Assert.Contains("global::System.Single.PositiveInfinity", generatedRegistry);
        Xunit.Assert.Contains("global::System.Single.NegativeInfinity", generatedRegistry);
        Xunit.Assert.Contains("global::System.Double.NaN", generatedRegistry);
        Xunit.Assert.Contains("global::System.Double.PositiveInfinity", generatedRegistry);
        Xunit.Assert.Contains("global::System.Double.NegativeInfinity", generatedRegistry);
        Xunit.Assert.DoesNotContain("NaNf", generatedRegistry, StringComparison.Ordinal);
        Xunit.Assert.DoesNotContain("NaNd", generatedRegistry, StringComparison.Ordinal);
        Xunit.Assert.DoesNotContain("Infinityf", generatedRegistry, StringComparison.Ordinal);
        Xunit.Assert.DoesNotContain("Infinityd", generatedRegistry, StringComparison.Ordinal);
        Xunit.Assert.DoesNotContain("-Infinityf", generatedRegistry, StringComparison.Ordinal);
        Xunit.Assert.DoesNotContain("-Infinityd", generatedRegistry, StringComparison.Ordinal);
        Xunit.Assert.DoesNotContain(
            outputCompilation.GetDiagnostics(cancellationToken),
            static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void Generator_EmitsCompilableExtremeFloatingPointArguments()
    {
        const string source = """
            using NextUnit;

            public sealed class ExtremeFloatingPointTests
            {
                [Test]
                [Arguments(float.MaxValue)]
                [Arguments(float.MinValue)]
                public void FloatTest(float value)
                {
                }

                [Test]
                [Arguments(double.MaxValue)]
                [Arguments(double.MinValue)]
                public void DoubleTest(double value)
                {
                }
            }
            """;

        var (generatedRegistry, outputCompilation) = RunGenerator(source);
        var cancellationToken = TestContext.Current.CancellationToken;

        // "G9" for float and "G17" for double guarantee round-trip precision on every
        // runtime, unlike the bare (culture-invariant, no-format) ToString() this
        // generator used to call, which can fall back to 15/7 significant digits on
        // some hosts and round float.MaxValue/double.MaxValue (and MinValue) out of
        // the type's representable range.
        Xunit.Assert.Contains("3.40282347E+38f", generatedRegistry);
        Xunit.Assert.Contains("-3.40282347E+38f", generatedRegistry);
        Xunit.Assert.Contains("1.7976931348623157E+308d", generatedRegistry);
        Xunit.Assert.Contains("-1.7976931348623157E+308d", generatedRegistry);
        Xunit.Assert.DoesNotContain(
            outputCompilation.GetDiagnostics(cancellationToken),
            static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    private static (string GeneratedRegistry, Compilation OutputCompilation) RunGenerator(
        string source,
        IEnumerable<MetadataReference>? additionalReferences = null)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var syntaxTree = CSharpSyntaxTree.ParseText(source, cancellationToken: cancellationToken);
        var references = GetPlatformReferences()
            .Concat(
            [
                MetadataReference.CreateFromFile(typeof(TestAttribute).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(TestApplication).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(NextUnit.Platform.NextUnitApplicationBuilderExtensions).Assembly.Location)
            ])
            .Concat(additionalReferences ?? []);
        var compilation = CSharpCompilation.Create(
            $"GeneratedExecutionPath_{Guid.NewGuid():N}",
            [syntaxTree],
            references,
            new CSharpCompilationOptions(OutputKind.ConsoleApplication));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new NextUnitGenerator().AsSourceGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(
            compilation,
            out var outputCompilation,
            out _,
            cancellationToken);

        var generatedRegistry = driver.GetRunResult()
            .Results
            .SelectMany(static result => result.GeneratedSources)
            .Single(static sourceResult => sourceResult.HintName == "GeneratedTestRegistry.g.cs")
            .SourceText
            .ToString();

        return (generatedRegistry, outputCompilation);
    }

    private static MetadataReference CreateFakeTasksReference()
    {
        const string source = """
            namespace System.Threading.Tasks
            {
                public sealed class Task
                {
                }

                public readonly struct ValueTask
                {
                }
            }
            """;

        var cancellationToken = TestContext.Current.CancellationToken;
        var compilation = CSharpCompilation.Create(
            "FakeTasks",
            [CSharpSyntaxTree.ParseText(source, cancellationToken: cancellationToken)],
            GetPlatformReferences(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var emitResult = compilation.Emit(stream, cancellationToken: cancellationToken);
        Xunit.Assert.True(
            emitResult.Success,
            string.Join(Environment.NewLine, emitResult.Diagnostics));

        return MetadataReference.CreateFromImage(
            stream.ToArray(),
            new MetadataReferenceProperties(
                aliases: ImmutableArray.Create("FakeTasks")));
    }

    private static MetadataReference[] GetPlatformReferences() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Select(static path => MetadataReference.CreateFromFile(path))
        .ToArray();
}
