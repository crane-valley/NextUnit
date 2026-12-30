using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using NextUnit.TestIndex;

namespace NextUnit.Generator.Tests;

public sealed class TestIndexTests
{
    private const string Source = """
        using System;
        using System.Collections.Generic;
        using NextUnit;

        namespace Suite;

        public class Tests
        {
            [Test, Arguments(3), Explicit("private reason")] public void Echo(int n) { }
            [Test, Arguments("private value"), Repeat(2), DisplayName("private label")] public void Echo(string s) { }
            [Test, Repeat(1), Skip("private reason")] public void Once() { }
            [Test] public void Grid([Matrix(7, 9)] int n) { }
        }
        """;

    private const string Dynamic = """
        public class More
        {
            public static IEnumerable<int> Numbers() => throw new Exception();
            public static IEnumerable<string> Words() => throw new Exception();
            [Test, TestData(nameof(Numbers))] public void Mixed(int n) { }
            [Test, TestData(nameof(Words))] public void Mixed(string s) { }
            [Test, ClassDataSource<List<int>>] public void FromClass(int n) { }
            [Test] public void Combine([ValuesFromMember(nameof(Numbers))] int n, [Values(3, 4)] int x) { }
        }
        """;

    [Fact]
    public async Task IndexRequiresAnExplicitOptInAsync()
    {
        using var disabled = await CompileAsync(Source, null);
        using var unknown = await CompileAsync(Source, "maybe");
        Assert.Throws<InvalidDataException>(() => IndexExporter.Export(disabled, "hash"));
        Assert.Throws<InvalidDataException>(() => IndexExporter.Export(unknown, "hash"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompiledIndexUsesBaseIdsAndOmitsArgumentValuesAndLabelsAsync(bool compact)
    {
        using var assembly = await CompileAsync(Source, "True", compact);
        var encoded = IndexExporter.Export(assembly, "hash").Encode();
        Xunit.Assert.DoesNotContain("private", Encoding.UTF8.GetString(encoded));
        using var input = new MemoryStream(encoded);
        var document = IndexDocument.Read(input, "hash");
        var list = Query(document);
        Assert.Equal(6, list.GetProperty("known").GetInt32());
        Assert.Equal(0, list.GetProperty("dynamic").GetInt32());
        Assert.Equal(5, list.GetProperty("entries").GetArrayLength());
        Assert.True(Query(document, "Suite.Tests.Echo[0]").GetProperty("explicit").GetBoolean());
        Assert.False(Query(document, "Suite.Tests.Echo[0]#0").GetProperty("explicit").GetBoolean());
        Assert.True(Query(document, "Suite.Tests.Once#0").GetProperty("skipped").GetBoolean());
        foreach (var uid in new[] { "Echo[0]#1", "Grid[M0]", "Grid[M1]" })
        {
            Assert.Equal("known", Query(document, "Suite.Tests." + uid).GetProperty("resolution").GetString());
        }

        foreach (var uid in new[] { "Echo[0]#2", "Echo[0]#01", "Echo[0]#+1", "Echo[0]#-1", "Echo[0]#", "Once", "Grid[M2]" })
        {
            Assert.Equal("absent", Query(document, "Suite.Tests." + uid).GetProperty("resolution").GetString());
        }
    }

    [Fact]
    public async Task UnresolvedSourcesNeverProduceANegativeAnswerAsync()
    {
        using var assembly = await CompileAsync(Source + "\n" + Dynamic, "true");
        var document = IndexExporter.Export(assembly, "hash");
        using var input = new MemoryStream(document.Encode());
        var index = IndexDocument.Read(input, "hash");
        Assert.Equal(3, Query(index).GetProperty("dynamic").GetInt32());
        Assert.Equal("known", Query(index, "Suite.Tests.Once#0").GetProperty("resolution").GetString());
        Assert.Equal("runtimeRequired", Query(index, "Suite.More.Mixed[0]").GetProperty("resolution").GetString());
        Assert.Equal("runtimeRequired", Query(index, "Other").GetProperty("resolution").GetString());
    }

    [Theory]
    [InlineData("""{"schema":1,"entries":[]}""")]
    [InlineData("""{"schema":1,"artifactSha256":"hash","entries":[null,null,]}""")]
    [InlineData("""{"schema":1,"artifactSha256":"hash","entries":null}""")]
    [InlineData("""{"schema":1,"schema":1,"artifactSha256":"hash","entries":[]}""")]
    [InlineData("""{"schema":1,"artifactSha256":"hash","entries":[],"unknown":true}""")]
    [InlineData("""{"schema":1,"artifactSha256":"hash","entries":[{}]}""")]
    [InlineData("""{"schema":1,"artifactSha256":"hash","entries":[{"kind":"case","key":null,"repeat":0,"explicit":false,"skipped":false}]}""")]
    public void RejectsMalformedJson(string json)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(json));
        Assert.Throws<JsonException>(() => IndexDocument.Read(input, "hash"));
    }

    [Fact]
    public void RejectsMismatchesDuplicatesAndExpansionBeyondTheLimit()
    {
        var first = new IndexEntry("case", "Suite.Tests.A", 50_000, false, false);
        var source = new IndexEntry("member", "Suite.Tests.B", 0, false, false);
        var valid = new IndexDocument(1, "hash", [first, source]);
        using var input = new MemoryStream(valid.Encode());
        Assert.Throws<InvalidDataException>(() => IndexDocument.Read(input, "different"));
        using var oversized = new MemoryStream(new byte[IndexDocument.MaxBytes + 1]);
        Assert.Throws<InvalidDataException>(() => IndexDocument.Read(oversized, "hash"));
        using var otherVersion = new MemoryStream("""{"schema":2,"artifactSha256":"hash","entries":[]}"""u8.ToArray());
        Assert.Throws<InvalidDataException>(() => IndexDocument.Read(otherVersion, "hash"));
        using var missingEntry = new MemoryStream("""{"schema":1,"artifactSha256":"hash","entries":[null]}"""u8.ToArray());
        Assert.Throws<InvalidDataException>(() => IndexDocument.Read(missingEntry, "hash"));
        foreach (IndexEntry[] entries in new IndexEntry[][]
        {
            [first, first with { Repeat = 1 }],
            [first, source with { Kind = "case" }],
            [source, source],
            [source with { Repeat = 1 }],
            [source with { Kind = "unknown" }],
            [first with { Repeat = -1 }],
            [first with { Repeat = int.MaxValue }],
            [first with { Key = "" }],
            [first with { Key = "row#1" }],
            [first with { Key = "row\n" }],
            [first with { Key = new string('a', IndexDocument.MaxKeyLength + 1) }],
        })
        {
            Assert.Throws<InvalidDataException>(() => (valid with { Entries = entries }).Encode());
        }
    }

    private static JsonElement Query(IndexDocument document, string? uid = null)
    {
        using var output = new MemoryStream();
        document.Query(output, uid);
        return JsonSerializer.Deserialize<JsonElement>(output.ToArray());
    }

    private static async Task<MemoryStream> CompileAsync(string source, string? enabled, bool compact = false)
    {
        var token = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source, OutputKind.DynamicallyLinkedLibrary, token, compact ? [GeneratorDriverHarness.HidePlanReader] : null);
        var options = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.NextUnitCompactRepeats"] = compact.ToString(),
        };
        if (enabled is not null)
        {
            options.Add("build_property.NextUnitGenerateTestIndex", enabled);
        }

        GeneratorDriverHarness.CreateDriver(false, new GeneratorDriverHarness.GlobalOptionsProvider(options))
            .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics, token);
        Assert.Empty(diagnostics);
        using var buffer = new MemoryStream();
        var result = generated.Emit(buffer, cancellationToken: token);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return new MemoryStream(buffer.ToArray());
    }
}
