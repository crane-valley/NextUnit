using Microsoft.CodeAnalysis;

namespace NextUnit.Generator.Tests;

public sealed class SkipConditionEmissionTests
{
    private const string AssemblyThatSeesCoreInternals = "NextUnit.Generator.Tests";

    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading;
        using NextUnit;
        using NextUnit.Internal;

        namespace TestProject;

        public enum Place { Here, There = 5 }

        public class NeedsAttribute : SkipConditionAttribute
        {
            private readonly string _text;
            public NeedsAttribute(string? name) => _text = $"string:{name ?? "null"}";
            public NeedsAttribute(object? value) => _text = $"object:{value ?? "null"}";
            public NeedsAttribute(Type type, params int[] numbers) => _text = $"{type.Name}:{string.Join(",", numbers)}";
            public Place Place { get; set; }
            public string? @event;
            public override string? GetSkipReason() => $"{_text}:{Place}:{@event}";
        }

        internal sealed class PassAttribute : SkipConditionAttribute
        {
            public override string? GetSkipReason() => null;
        }

        [Needs("base")]
        public class BaseTests
        {
            [Pass] public virtual void Overridden() { }
        }

        [Pass]
        public class Tests : BaseTests
        {
            public static IEnumerable<object[]> Rows => [[1]];

            [Test, Pass] public void Inherited() { }
            [Test, Needs("quo\"te")] public void Text() { }
            [Test, Needs((string?)null)] public void NullText() { }
            [Test, Needs((object?)null)] public void NullObject() { }
            [Test, Needs((object)"boxed")] public void Boxed() { }
            [Test, Needs(typeof(List<int>), 1, 2, Place = Place.There, @event = "x")] public void Named() { }
            [Test, Needs("override")] public override void Overridden() { }
            [Test, Needs("rows"), TestData(nameof(Rows))] public void Data(int row) { }
            [Test, Needs("values")] public void Values([Values(1)] int row) { }

            public static string[] ReadRows(CancellationToken token)
            {
                var registry = GeneratedTestRegistryStore.Current!;
                return [.. registry.TestCases.Where(static test => test.SkipCondition is not null).Select(static test => $"{test.MethodName}={test.SkipCondition!()}"),
                    .. registry.TestDataDescriptors.Select(static test => $"{test.MethodName}={test.SkipCondition!()}"),
                    .. registry.CombinedDataSourceDescriptors.Select(static test => $"{test.MethodName}={test.SkipCondition!()}")];
            }
        }

        public class Unconditional
        {
            [Test] public void Run() { }
            public static string[] ReadRows(CancellationToken token) =>
                [.. GeneratedTestRegistryStore.Current!.TestCases.Where(static test => test.SkipCondition is null).Select(static test => test.MethodName)];
        }
        """;

    [Fact]
    public async Task Conditions_AreCreatedAsDeclaredAsync()
    {
        var token = TestContext.Current.CancellationToken;
        var generated = await GenerateAsync(Source, token);

        Xunit.Assert.Equal(
            [
                "Boxed=object:boxed:Here:",
                "Data=string:rows:Here:",
                "Inherited=string:base:Here:",
                "Named=List`1:1,2:There:x",
                "NullObject=object:null:Here:",
                "NullText=string:null:Here:",
                "Overridden=string:override:Here:",
                "Text=string:quo\"te:Here:",
                "Values=string:values:Here:"
            ],
            GeneratorDriverHarness.ReadRows(generated.Compilation, "TestProject.Tests", token).Order(StringComparer.Ordinal));
        Xunit.Assert.Equal(["Run"], GeneratorDriverHarness.ReadRows(generated.Compilation, "TestProject.Unconditional", token));
        Assert.Empty(generated.Diagnostics);
    }

    [Theory]
    [InlineData("[Hidden] public void Run() { }")]
    [InlineData("[Open(typeof(Secret))] public void Run() { }")]
    [InlineData("[Open(null, Types = new[] { typeof(Secret) })] public void Run() { }")]
    public async Task UnreachableCondition_IsReportedAsync(string test)
    {
        var generated = await GenerateAsync($$"""
            using System;
            using NextUnit;
            public sealed class OpenAttribute(Type? type) : SkipConditionAttribute
            {
                public Type[] Types { get; set; } = [];
                public override string? GetSkipReason() => type?.Name;
            }
            public class Tests
            {
                private sealed class Secret;
                private sealed class HiddenAttribute : SkipConditionAttribute { public override string? GetSkipReason() => null; }
                [Test] {{test}}
            }
            """, TestContext.Current.CancellationToken);

        Assert.Equal("NEXTUNIT016", Assert.Single(generated.Diagnostics).Id);
        Xunit.Assert.Empty(generated.Compilation.GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
    }

    private static async Task<(Compilation Compilation, IReadOnlyList<Diagnostic> Diagnostics)> GenerateAsync(string source, CancellationToken token)
    {
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source, OutputKind.DynamicallyLinkedLibrary, token, assemblyName: AssemblyThatSeesCoreInternals);
        GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false)
            .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics, token);
        return (generated, diagnostics);
    }
}
