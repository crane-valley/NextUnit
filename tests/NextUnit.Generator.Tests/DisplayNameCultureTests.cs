using System.Globalization;
using Microsoft.CodeAnalysis;

namespace NextUnit.Generator.Tests;

public sealed class DisplayNameCultureTests
{
    private const string NegativeArgumentsSource = """
        using NextUnit;

        namespace TestProject;

        public enum Direction
        {
            Backward = -1,
            Forward = 1
        }

        public class DisplayNameTests
        {
            [Test]
            [Arguments(-5, -2.5, -1L, Direction.Backward)]
            public void Negate(int count, double ratio, long ticks, Direction direction)
            {
            }
        }
        """;

    [Fact]
    public async Task DisplayName_OnlyExpandsPlaceholdersInTheTemplateAsync()
    {
        using var ambient = AmbientCulture.Set("sv-SE");
        var registry = await GenerateRegistryAsync("""
            using NextUnit;

            public class Labels
            {
                [Test]
                [DisplayName("Row {0}/{0}/{01}/{9}/{2147483648}/{}")]
                [Arguments("part {1}", "second")]
                public void Inline(string first, string second) { }

                [Test]
                [DisplayName("Matrix {0} = {1}")]
                public void MatrixRow([Matrix("part {1}")] string first, [Matrix(3)] int second) { }
            }
            """);

        Assert.Equal(
            new[] { """Row "part {1}"/"part {1}"/{01}/{9}/{2147483648}/{}""", """Matrix "part {1}" = 3""" },
            GeneratorDriverHarness.ReadPlan(registry).Select(static test => test.DisplayName).ToArray());
    }

    [Fact]
    public async Task NegativeArguments_AreDisplayedWithTheInvariantCultureAsync()
    {
        using var ambient = AmbientCulture.Set("sv-SE");
        AssertTheAmbientCultureWouldDifferOnItsOwn();

        var registry = await GenerateRegistryAsync(NegativeArgumentsSource);

        Assert.Equal(
            "Negate(-5, -2.5, -1, Direction.-1)",
            GeneratorDriverHarness.ReadPlan(registry).Single().DisplayName);
    }

    [Fact]
    public async Task NegativeArguments_ProduceCompilableSourceAsync()
    {
        using var ambient = AmbientCulture.Set("sv-SE");
        AssertTheAmbientCultureWouldDifferOnItsOwn();

        var cancellationToken = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            NegativeArgumentsSource,
            OutputKind.ConsoleApplication,
            cancellationToken);

        GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false)
            .RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out _, cancellationToken);

        var errors = outputCompilation.GetDiagnostics(cancellationToken)
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(static diagnostic => diagnostic.ToString())
            .ToArray();

        Xunit.Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors));
    }

    private static void AssertTheAmbientCultureWouldDifferOnItsOwn()
    {
        Xunit.Assert.NotEqual("-5", (-5).ToString(CultureInfo.CurrentCulture));
        Xunit.Assert.NotEqual("-2.5", (-2.5).ToString(CultureInfo.CurrentCulture));
    }

    private static async Task<string> GenerateRegistryAsync(string source)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var compilation = await GeneratorDriverHarness.CreateCompilationAsync(
            source,
            OutputKind.DynamicallyLinkedLibrary,
            cancellationToken);
        var driver = GeneratorDriverHarness.CreateDriver(trackIncrementalGeneratorSteps: false)
            .RunGenerators(compilation, cancellationToken);

        return driver.GetRunResult().Results.Single().GeneratedSources
            .Single(static generated => generated.HintName == "GeneratedTestRegistry.g.cs")
            .SourceText
            .ToString();
    }

    private readonly struct AmbientCulture : IDisposable
    {
        private readonly CultureInfo _culture;

        private AmbientCulture(CultureInfo culture)
        {
            _culture = culture;
        }

        public static AmbientCulture Set(string name)
        {
            var scope = new AmbientCulture(CultureInfo.CurrentCulture);
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
            return scope;
        }

        public void Dispose()
        {
            CultureInfo.CurrentCulture = _culture;
        }
    }
}
