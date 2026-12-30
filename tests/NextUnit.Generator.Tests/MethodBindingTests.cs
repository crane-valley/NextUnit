using Microsoft.CodeAnalysis;

namespace NextUnit.Generator.Tests;

public sealed class MethodBindingTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OverloadDependencies_AreValidatedInEitherOrderAsync(bool first)
    {
        const string row = "[Test, Arguments(1), DependsOn(nameof(B))] public void A(int x) {}";
        const string plain = "[Test] public void A() {}";
        var result = await GenerateAsync($$"""
            {{(first ? row : plain)}}
            {{(first ? plain : row)}}
            [Test, DependsOn(nameof(A))] public void B() {}
            """);

        Xunit.Assert.Equal(2, result.Diagnostics.Count(d => d.Id == "NEXTUNIT001"));
        Xunit.Assert.DoesNotContain(result.Diagnostics, d => d.Id == "NEXTUNIT018");
    }

    [Theory]
    [InlineData("[Test, Arguments(1)] public void A(int x) {}", "[Test, Arguments(\"x\")] public void A(string x) {}")]
    [InlineData("[Test] public void A() {}", "[Test] public void A(CancellationToken ct) {}")]
    [InlineData("[Test] public void A([Matrix(1)] int x) {}", "[Test] public void A([Matrix(1L)] long x) {}")]
    [InlineData("[Test] public void A([Values(1)] int x) {}", "[Test] public void A([Values(2)] long x) {}")]
    public async Task CollidingCaseIds_ReportBuildErrorAsync(string first, string second)
    {
        var result = await GenerateAsync(first + "\n" + second);
        var error = Xunit.Assert.Single(result.Diagnostics);
        Xunit.Assert.Equal("NEXTUNIT018", error.Id);
        Xunit.Assert.Equal(DiagnosticSeverity.Error, error.Severity);
    }

    [Fact]
    public async Task EmptyInlineSource_DoesNotReserveAnIdAsync()
    {
        var result = await GenerateAsync("""
            public static int[] Rows => [1];
            [Test] public void A([Values()] int x) {}
            [Test] public void A([Values(1)] long x) {}
            [Test] public void A([ValuesFromMember(nameof(Rows))] int x, [Values()] long y) {}
            """);
        Xunit.Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public async Task KeywordIdentifiers_AreEscapedOnlyInCodeAsync()
    {
        var result = await GenerateAsync("""
            [Before(LifecycleScope.Test)] public void @event() {}
            public static object[][] @return() => [[1]];
            [Test, TestData(nameof(@return))] public void @class(int value) {}
            [Test, Arguments(1)] public void @switch(int value) {}
            [Test] public void @if() {}
            """);
        Xunit.Assert.Empty(result.Diagnostics);
        var registry = RegistryText(result);
        Xunit.Assert.Contains(GeneratorDriverHarness.ReadPlan(registry), test => test.Id.Value == "T.switch[0]");
        Assert.Equal("T.class", GeneratorDriverHarness.ReadSources(registry).TestData.Single().BaseId);
        Xunit.Assert.Contains(".@event()", registry);
        Xunit.Assert.Contains(".@return()", registry);
        Xunit.Assert.Contains(".@class(", registry);
        Xunit.Assert.Contains(".@if()", registry);
    }

    [Fact]
    public async Task DuplicateDeferredSources_RejectIdenticalPlaceholderIdsAsync()
    {
        var result = await GenerateAsync("""
            public static object[][] Rows() => [[1]];
            [Test, TestData(nameof(Rows), DeferredEnumeration = true)] public void A(int value) {}
            [Test, Repeat(2), TestData(nameof(Rows), DeferredEnumeration = true)] public void A(long value) {}
            """);
        Xunit.Assert.Equal("NEXTUNIT018", Xunit.Assert.Single(result.Diagnostics).Id);
    }

    [Fact]
    public async Task DenseAcyclicGraph_DoesNotRevisitEveryPathAsync()
    {
        var methods = Enumerable.Range(0, 40).Select(i =>
        {
            var dependencies = string.Join(", ", Enumerable.Range(0, i).Select(j => $"nameof(A{j})"));
            return $"[Test, DependsOn({dependencies})] public void A{i}() {{}}";
        });
        var result = await GenerateAsync(string.Join("\n", methods));
        Xunit.Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public async Task NullArraysAndInvalidTimeout_PreserveOtherTestsAsync()
    {
        var result = await GenerateAsync("""
            [Test, NotInParallel(null!), DependsOn(null!), NextUnit.Timeout(-2)] public void A() {}
            [Test] public void B() {}
            """);
        Xunit.Assert.Empty(result.Diagnostics);
        var cases = GeneratorDriverHarness.ReadPlan(RegistryText(result));
        Assert.Equal(new[] { "T.A", "T.B" }, cases.Select(static test => test.Id.Value).ToArray());
        Assert.Null(cases[0].TimeoutMs);
        Assert.True(cases[0].Parallel.NotInParallel);
    }

    private static string RegistryText(GeneratorDriverRunResult result) =>
        result.GeneratedTrees.Single(t => t.FilePath.EndsWith("GeneratedTestRegistry.g.cs", StringComparison.Ordinal))
            .GetText(TestContext.Current.CancellationToken).ToString();

    private static async Task<GeneratorDriverRunResult> GenerateAsync(string members)
    {
        var token = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            $"using NextUnit; using System.Threading; public class T {{ {members} }}",
            OutputKind.DynamicallyLinkedLibrary, token);
        var driver = GeneratorDriverHarness.CreateDriver(false)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _, token);
        Xunit.Assert.DoesNotContain(output.GetDiagnostics(token), d => d.Severity == DiagnosticSeverity.Error);
        return driver.GetRunResult();
    }
}
