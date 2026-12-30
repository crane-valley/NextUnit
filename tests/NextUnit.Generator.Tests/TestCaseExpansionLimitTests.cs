using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using NextUnit.Internal;

namespace NextUnit.Generator.Tests;

public class TestCaseExpansionLimitTests
{
    private const string ExpansionLimitId = "NEXTUNIT013";
    private const string OverrideUnusableId = "NEXTUNIT014";

    [Fact]
    public async Task Repeat_AboveTheDefaultLimit_ReportsAsync()
    {
        var source = """
            using NextUnit;

            namespace TestProject;

            public class RepeatTests
            {
                [Test]
                [Repeat(10001)]
                public void Repeated()
                {
                }
            }
            """;

        await VerifyAsync(source, expectExpansionLimitDiagnostic: true);
    }

    [Fact]
    public async Task Repeat_AtTheDefaultLimit_ReportsNothingAsync()
    {
        var source = """
            using NextUnit;

            namespace TestProject;

            public class RepeatTests
            {
                [Test]
                [Repeat(4)]
                public void Repeated()
                {
                }
            }
            """;

        await VerifyAsync(source, expectExpansionLimitDiagnostic: false, configuredLimit: "4");
    }

    [Fact]
    public async Task ArgumentsTimesRepeat_AboveTheDefaultLimit_ReportsAsync()
    {
        var source = """
            using NextUnit;

            namespace TestProject;

            public class ArgumentTests
            {
                [Test]
                [Arguments(1)]
                [Arguments(2)]
                [Arguments(3)]
                [Repeat(4000)]
                public void Repeated(int value)
                {
                }
            }
            """;

        await VerifyAsync(source, expectExpansionLimitDiagnostic: true);
    }

    [Fact]
    public async Task ArgumentsTimesRepeat_OverflowingIntArithmetic_ReportsAsync()
    {
        // 2 x int.MaxValue wraps to -2 in int arithmetic, which is under any limit.
        var source = """
            using NextUnit;

            namespace TestProject;

            public class OverflowTests
            {
                [Test]
                [Arguments(1)]
                [Arguments(2)]
                [Repeat(2147483647)]
                public void Repeated(int value)
                {
                }
            }
            """;

        await VerifyAsync(source, expectExpansionLimitDiagnostic: true);
    }

    [Fact]
    public async Task Matrix_AboveTheDefaultLimit_ReportsAsync()
    {
        var source = MatrixSource(parameterCount: 4, valuesPerParameter: 11);

        await VerifyAsync(source, expectExpansionLimitDiagnostic: true);
    }

    [Fact]
    public async Task Matrix_OverflowingIntArithmetic_ReportsAsync()
    {
        // 256^4 is 2^32, which is 0 in int arithmetic.
        var source = MatrixSource(parameterCount: 4, valuesPerParameter: 256);

        await VerifyAsync(source, expectExpansionLimitDiagnostic: true);
    }

    [Fact]
    public async Task Matrix_OversizedBeforeAnEmptyOne_ReportsAsync()
    {
        // The empty parameter makes the product zero only after the earlier ones have been multiplied.
        var source = """
            using NextUnit;

            namespace TestProject;

            public class MatrixTests
            {
                [Test]
                public void Combined(
                    [Matrix(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10)] int p0,
                    [Matrix(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10)] int p1,
                    [Matrix(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10)] int p2,
                    [Matrix(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10)] int p3,
                    [Matrix()] int p4)
                {
                }
            }
            """;

        await VerifyAsync(source, expectExpansionLimitDiagnostic: true);
    }

    [Fact]
    public async Task Matrix_EmptyBeforeAnOversizedOne_ReportsNothingAsync()
    {
        var source = """
            using NextUnit;

            namespace TestProject;

            public class MatrixTests
            {
                [Test]
                public void Combined(
                    [Matrix()] int p0,
                    [Matrix(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10)] int p1,
                    [Matrix(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10)] int p2,
                    [Matrix(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10)] int p3,
                    [Matrix(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10)] int p4)
                {
                }
            }
            """;

        await VerifyAsync(source, expectExpansionLimitDiagnostic: false);
    }

    [Fact]
    public async Task MatrixExclusionTimesRepeat_UnderTheLimitAfterExclusion_ReportsNothingAsync()
    {
        var source = """
            using NextUnit;

            namespace TestProject;

            public class MatrixTests
            {
                [Test]
                [MatrixExclusion(2)]
                [Repeat(2)]
                public void Combined([Matrix(1, 2)] int p0)
                {
                }
            }
            """;

        await VerifyAsync(source, expectExpansionLimitDiagnostic: false, configuredLimit: "3");
    }

    [Fact]
    public async Task MatrixExclusionTimesRepeat_OverTheLimitAfterExclusion_ReportsAsync()
    {
        var source = """
            using NextUnit;

            namespace TestProject;

            public class MatrixTests
            {
                [Test]
                [MatrixExclusion(3)]
                [Repeat(2)]
                public void Combined([Matrix(1, 2)] int p0)
                {
                }
            }
            """;

        await VerifyAsync(source, expectExpansionLimitDiagnostic: true, configuredLimit: "3");
    }

    [Fact]
    public async Task ExpansionLimit_SuppressedInEditorConfig_StillReportsAsync()
    {
        var source = MatrixSource(parameterCount: 4, valuesPerParameter: 11);

        var test = new CSharpSourceGeneratorVerifier<NextUnitGenerator>.Test
        {
            TestCode = source,
            TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck,
        };

        test.TestState.AnalyzerConfigFiles.Add((
            "/.globalconfig",
            """
            is_global = true
            dotnet_diagnostic.NEXTUNIT013.severity = none
            """));

        test.ExpectedDiagnostics.Add(new DiagnosticResult(ExpansionLimitId, DiagnosticSeverity.Error));

        await test.RunAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Matrix_SaturatingTheProjection_ReportsABoundRatherThanACountAsync()
    {
        // 2^63 is past long.MaxValue, so the projection saturates and is no longer a count.
        var source = MatrixSource(parameterCount: 63, valuesPerParameter: 2);

        await VerifyAsync(
            source,
            expectExpansionLimitDiagnostic: true,
            expectedMessage: "Test 'TestProject.MatrixTests.Combined' expands to more than 10000 test cases, " +
                "which exceeds the limit of 10000. Reduce the [Matrix], [Arguments], [Repeat], or [Values] " +
                "values, or raise the limit with <NextUnitMaxTestCasesPerMethod> in the project file.");
    }

    [Fact]
    public async Task Matrix_WithinTheDefaultLimit_ReportsNothingAsync()
    {
        var source = MatrixSource(parameterCount: 2, valuesPerParameter: 3);

        await VerifyAsync(source, expectExpansionLimitDiagnostic: false);
    }

    [Fact]
    public async Task Matrix_AboveAConfiguredLimit_ReportsAsync()
    {
        var source = MatrixSource(parameterCount: 2, valuesPerParameter: 3);

        await VerifyAsync(source, expectExpansionLimitDiagnostic: true, configuredLimit: "8");
    }

    [Fact]
    public async Task Matrix_AtAConfiguredLimit_ReportsNothingAsync()
    {
        var source = MatrixSource(parameterCount: 2, valuesPerParameter: 3);

        await VerifyAsync(source, expectExpansionLimitDiagnostic: false, configuredLimit: "9");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("not-a-number")]
    [InlineData("100O")]
    [InlineData("2147483648")]
    public async Task ConfiguredLimit_Unusable_ReportsAsync(string configuredLimit)
    {
        var source = MatrixSource(parameterCount: 2, valuesPerParameter: 3);

        await VerifyAsync(
            source,
            expectExpansionLimitDiagnostic: false,
            configuredLimit: configuredLimit,
            expectedUnusableOverride: configuredLimit);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ConfiguredLimit_Blank_UsesTheDefaultSilentlyAsync(string configuredLimit)
    {
        // MSBuild writes an empty value for every project that never set the property.
        var source = MatrixSource(parameterCount: 2, valuesPerParameter: 3);

        await VerifyAsync(source, expectExpansionLimitDiagnostic: false, configuredLimit: configuredLimit);
    }

    [Fact]
    public async Task ConfiguredLimit_Unusable_StillAppliesTheDefaultAsync()
    {
        var source = """
            using NextUnit;

            namespace TestProject;

            public class RepeatTests
            {
                [Test]
                [Repeat(10001)]
                public void Repeated()
                {
                }
            }
            """;

        await VerifyAsync(
            source,
            expectExpansionLimitDiagnostic: true,
            configuredLimit: "0",
            expectedUnusableOverride: "0");
    }

    [Fact]
    public async Task ConfiguredLimit_Unusable_ReportsTheValueAndTheDefaultAsync()
    {
        var source = MatrixSource(parameterCount: 2, valuesPerParameter: 3);

        await VerifyAsync(
            source,
            expectExpansionLimitDiagnostic: false,
            configuredLimit: "100O",
            expectedUnusableOverride: "100O",
            expectedOverrideMessage: "The <NextUnitMaxTestCasesPerMethod> value '100O' is not a positive 32-bit " +
                "integer. Set it to a value between 1 and 2147483647, or remove the property to use the default " +
                "limit of 10000.");
    }

    [Fact]
    public async Task OverrideUnusable_SuppressedInEditorConfig_StillReportsAsync()
    {
        var source = MatrixSource(parameterCount: 2, valuesPerParameter: 3);

        var test = new CSharpSourceGeneratorVerifier<NextUnitGenerator>.Test
        {
            TestCode = source,
            TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck,
        };

        test.TestState.AnalyzerConfigFiles.Add((
            "/.globalconfig",
            """
            is_global = true
            build_property.NextUnitMaxTestCasesPerMethod = 100O
            dotnet_diagnostic.NEXTUNIT014.severity = none
            """));

        test.ExpectedDiagnostics.Add(new DiagnosticResult(OverrideUnusableId, DiagnosticSeverity.Error));

        await test.RunAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task BothOverrides_AreValidatedWhereEachIsReadAsync()
    {
        var source = MatrixSource(parameterCount: 2, valuesPerParameter: 3);

        await VerifyAsync(source, expectExpansionLimitDiagnostic: false, configuredLimit: "50");
        Assert.Throws<InvalidOperationException>(() => TestCaseExpansionLimits.Resolve("100O", registryBaseline: null));

        await VerifyAsync(
            source,
            expectExpansionLimitDiagnostic: false,
            configuredLimit: "100O",
            expectedUnusableOverride: "100O");
        Assert.Equal(50, TestCaseExpansionLimits.Resolve("50", registryBaseline: null));
    }

    [Fact]
    public async Task InlineParameterValues_AboveTheLimit_ReportAsync()
    {
        var source = ValuesSource(parameterCount: 7, valuesPerParameter: 4);

        await VerifyAsync(source, expectExpansionLimitDiagnostic: true);
    }

    [Fact]
    public async Task InlineParameterValues_BesideAnEmptyOne_ReportsNothingAsync()
    {
        var source = """
            using NextUnit;

            namespace TestProject;

            public class ValuesTests
            {
                [Test]
                public void Combined([Values] int none, [Values(1, 2, 3, 4, 5, 6)] int value)
                {
                }
            }
            """;

        await VerifyAsync(source, expectExpansionLimitDiagnostic: false, configuredLimit: "5");
    }

    [Fact]
    public async Task InlineParameterValues_WithinTheLimit_ReportNothingAsync()
    {
        var source = ValuesSource(parameterCount: 2, valuesPerParameter: 3);

        await VerifyAsync(source, expectExpansionLimitDiagnostic: false);
    }

    [Fact]
    public async Task InlineParameterValuesTimesRepeat_AboveTheLimit_ReportsAsync()
    {
        var source = """
            using NextUnit;

            namespace TestProject;

            public class ValuesTests
            {
                [Test]
                [Repeat(6)]
                public void Combined([Values(1, 2)] int value)
                {
                }
            }
            """;

        await VerifyAsync(
            source,
            expectExpansionLimitDiagnostic: true,
            configuredLimit: "10",
            expectedMessage:
                "Test 'TestProject.ValuesTests.Combined' expands to 12 test cases, which exceeds the " +
                "limit of 10. Reduce the [Matrix], [Arguments], [Repeat], or [Values] values, or raise " +
                "the limit with <NextUnitMaxTestCasesPerMethod> in the project file.");
    }

    [Fact]
    public async Task InlineParameterValuesTimesRepeat_AtTheLimit_ReportsNothingAsync()
    {
        var source = """
            using NextUnit;

            namespace TestProject;

            public class ValuesTests
            {
                [Test]
                [Repeat(5)]
                public void Combined([Values(1, 2)] int value)
                {
                }
            }
            """;

        await VerifyAsync(source, expectExpansionLimitDiagnostic: false, configuredLimit: "10");
    }

    [Fact]
    public async Task RepeatBesideARuntimeResolvedParameterSource_IsNotChargedAsync()
    {
        var source = """
            using System.Collections.Generic;
            using NextUnit;

            namespace TestProject;

            public class ValuesTests
            {
                public static IEnumerable<int> Sizes() => new[] { 1, 2, 3 };

                [Test]
                [Repeat(20)]
                public void Combined([ValuesFromMember(nameof(Sizes))] int size)
                {
                }
            }
            """;

        await VerifyAsync(source, expectExpansionLimitDiagnostic: false, configuredLimit: "10");
    }

    [Fact]
    public async Task RuntimeResolvedParameterSource_IsNotChargedForItsRuntimeExpansionAsync()
    {
        var source = """
            using System.Collections.Generic;
            using NextUnit;

            namespace TestProject;

            public class ValuesTests
            {
                public static IEnumerable<int> Sizes() => new[] { 1, 2, 3, 4, 5 };

                [Test]
                public void Combined([Values(1, 2)] int value, [ValuesFromMember(nameof(Sizes))] int size)
                {
                }
            }
            """;

        await VerifyAsync(source, expectExpansionLimitDiagnostic: false, configuredLimit: "2");
    }

    [Fact]
    public async Task LargeInlineParameterValues_BesideARuntimeSource_ReportNothingAsync()
    {
        var source = """
            using System.Collections.Generic;
            using NextUnit;

            namespace TestProject;

            public class ValuesTests
            {
                public static IEnumerable<int> Sizes() => new[] { 1, 2, 3 };

                [Test]
                public void Combined(
                    [Values(1, 2, 3, 4, 5, 6)] int a,
                    [Values(1, 2, 3, 4, 5, 6)] int b,
                    [ValuesFromMember(nameof(Sizes))] int size)
                {
                }
            }
            """;

        await VerifyAsync(source, expectExpansionLimitDiagnostic: false, configuredLimit: "10");
    }

    [Fact]
    public async Task LargeInlineParameterValues_BesideAClassValuesSource_ReportNothingAsync()
    {
        var source = """
            using System.Collections;
            using System.Collections.Generic;
            using NextUnit;

            namespace TestProject;

            public class Sizes : IEnumerable<int>
            {
                public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)new[] { 1, 2, 3 }).GetEnumerator();

                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            }

            public class ValuesTests
            {
                [Test]
                public void Combined(
                    [Values(1, 2, 3, 4, 5, 6)] int a,
                    [Values(1, 2, 3, 4, 5, 6)] int b,
                    [ValuesFrom<Sizes>] int size)
                {
                }
            }
            """;

        await VerifyAsync(source, expectExpansionLimitDiagnostic: false, configuredLimit: "10");
    }

    [Fact]
    public async Task InlineParameterValues_SaturatingTheProduct_ReportAsync()
    {
        var source = ValuesSource(parameterCount: 63, valuesPerParameter: 2);

        await VerifyAsync(source, expectExpansionLimitDiagnostic: true);
    }

    [Fact]
    public async Task RuntimeResolvedSource_IsNotChargedForItsRuntimeExpansionAsync()
    {
        var source = """
            using System.Collections.Generic;
            using NextUnit;

            namespace TestProject;

            public class DataTests
            {
                public static IEnumerable<object[]> Rows()
                {
                    yield return new object[] { 1 };
                    yield return new object[] { 2 };
                }

                [Test]
                [TestData(nameof(Rows))]
                public void Row(int value)
                {
                }
            }
            """;

        await VerifyAsync(source, expectExpansionLimitDiagnostic: false, configuredLimit: "1");
    }

    private static string MatrixSource(int parameterCount, int valuesPerParameter) =>
        ParameterizedSource("Matrix", "MatrixTests", parameterCount, valuesPerParameter);

    private static string ValuesSource(int parameterCount, int valuesPerParameter) =>
        ParameterizedSource("Values", "ValuesTests", parameterCount, valuesPerParameter);

    private static string ParameterizedSource(
        string attributeName,
        string className,
        int parameterCount,
        int valuesPerParameter)
    {
        var parameters = string.Join(
            "," + Environment.NewLine,
            Enumerable.Range(0, parameterCount).Select(parameterIndex =>
            {
                var values = string.Join(
                    ", ",
                    Enumerable.Range(0, valuesPerParameter)
                        .Select(value => value.ToString(CultureInfo.InvariantCulture)));

                return $"        [{attributeName}({values})] int p{parameterIndex.ToString(CultureInfo.InvariantCulture)}";
            }));

        return $$"""
            using NextUnit;

            namespace TestProject;

            public class {{className}}
            {
                [Test]
                public void Combined(
            {{parameters}})
                {
                }
            }
            """;
    }

    private static async Task VerifyAsync(
        string source,
        bool expectExpansionLimitDiagnostic,
        string? configuredLimit = null,
        string? expectedMessage = null,
        string? expectedUnusableOverride = null,
        string? expectedOverrideMessage = null)
    {
        var test = new CSharpSourceGeneratorVerifier<NextUnitGenerator>.Test
        {
            TestCode = source,
            TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck,
        };

        if (configuredLimit is not null)
        {
            // The file MSBuild writes for CompilerVisibleProperty, so the real key is exercised.
            test.TestState.AnalyzerConfigFiles.Add((
                "/.globalconfig",
                $"""
                is_global = true
                build_property.NextUnitMaxTestCasesPerMethod = {configuredLimit}
                """));
        }

        if (expectedUnusableOverride is not null)
        {
            var expectedOverride = new DiagnosticResult(OverrideUnusableId, DiagnosticSeverity.Error);

            if (expectedOverrideMessage is not null)
            {
                expectedOverride = expectedOverride.WithMessage(expectedOverrideMessage);
            }

            test.ExpectedDiagnostics.Add(expectedOverride);
        }

        if (expectExpansionLimitDiagnostic)
        {
            var expected = new DiagnosticResult(ExpansionLimitId, DiagnosticSeverity.Error);

            if (expectedMessage is not null)
            {
                expected = expected.WithMessage(expectedMessage);
            }

            test.ExpectedDiagnostics.Add(expected);
        }

        await test.RunAsync(TestContext.Current.CancellationToken);
    }
}
