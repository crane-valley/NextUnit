using System.Globalization;
using Microsoft.CodeAnalysis;
using NextUnit.Internal;
using NextUnit.Shared;

namespace NextUnit.Generator.Tests;

public class CombinedRepeatExpansionTests
{
    private const int MaxExercisableLimit = 1_000_000;

    private static readonly int _limit = TestCaseExpansionLimits.ResolveFromEnvironment(registryBaseline: null);

    [Fact]
    public async Task CombinedSourceWithRepeat_EmitsTheCountAsync()
    {
        var registry = await GenerateRegistryAsync("""
            using System.Collections.Generic;
            using NextUnit;

            namespace TestProject;

            public class CombinedTests
            {
                public static IEnumerable<int> Numbers() => new[] { 1, 2 };

                [Test]
                [Repeat(5)]
                public void Combine(
                    [ValuesFromMember(nameof(Numbers))] int number,
                    [Values("a", "b")] string label)
                {
                }
            }
            """);

        Assert.Contains("RepeatCount = 5,", registry);
    }

    [Fact]
    public async Task CombinedSourceWithoutRepeat_EmitsNoCountAsync()
    {
        var registry = await GenerateRegistryAsync("""
            using NextUnit;

            namespace TestProject;

            public class CombinedTests
            {
                [Test]
                public void Combine([Values(1, 2)] int number)
                {
                }
            }
            """);

        Assert.False(
            registry.Contains("RepeatCount", StringComparison.Ordinal),
            "A combined test without [Repeat] must not emit a repeat count.");
    }

    [Fact]
    public void ExpandSingle_WithRepeat_MultipliesTheProduct()
    {
        Assert.SkipWhen(_limit < 10, $"A configured cap of {_limit} cannot admit this expansion.");

        var testCases = CombinedDataSourceExpander
            .ExpandSingle(CreateDescriptor(repeatCount: 5, "x", "y"), registryMaxTestCasesPerMethod: null)
            .ToList();

        Assert.Equal(10, testCases.Count);
        Assert.Equal(10, testCases.Select(testCase => testCase.Id.Value).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void ExpandSingle_WithRepeat_SuffixesTheIdAndTheDisplayName()
    {
        Assert.SkipWhen(_limit < 10, $"A configured cap of {_limit} cannot admit this expansion.");

        var testCases = CombinedDataSourceExpander
            .ExpandSingle(CreateDescriptor(repeatCount: 2, "x", "y"), registryMaxTestCasesPerMethod: null)
            .ToList();

        Assert.Equal(
            new[]
            {
                "Tests.Combined.Repeat:Combined[0]#0",
                "Tests.Combined.Repeat:Combined[0]#1",
                "Tests.Combined.Repeat:Combined[1]#0",
                "Tests.Combined.Repeat:Combined[1]#1",
            },
            testCases.Select(testCase => testCase.Id.Value));

        Assert.Equal([0, 1, 0, 1], testCases.Select(testCase => testCase.RepeatIndex));
        Assert.All(testCases, testCase => Assert.EndsWith(
            $" (Repeat #{(testCase.RepeatIndex!.Value + 1).ToString(CultureInfo.InvariantCulture)})",
            testCase.DisplayName));
    }

    [Fact]
    public void ExpandSingle_WithRepeatOfOne_StillSuffixesTheId()
    {
        Assert.SkipWhen(_limit < 2, $"A configured cap of {_limit} cannot admit this expansion.");

        var testCases = CombinedDataSourceExpander
            .ExpandSingle(CreateDescriptor(repeatCount: 1, "x", "y"), registryMaxTestCasesPerMethod: null)
            .ToList();

        Assert.Equal(
            new[] { "Tests.Combined.Repeat:Combined[0]#0", "Tests.Combined.Repeat:Combined[1]#0" },
            testCases.Select(testCase => testCase.Id.Value));
    }

    [Fact]
    public void ExpandSingle_WithoutRepeat_KeepsTheBareIds()
    {
        Assert.SkipWhen(_limit < 2, $"A configured cap of {_limit} cannot admit this expansion.");

        var testCases = CombinedDataSourceExpander
            .ExpandSingle(CreateDescriptor(repeatCount: null, "x", "y"), registryMaxTestCasesPerMethod: null)
            .ToList();

        Assert.Equal(
            new[] { "Tests.Combined.Repeat:Combined[0]", "Tests.Combined.Repeat:Combined[1]" },
            testCases.Select(testCase => testCase.Id.Value));

        Assert.All(testCases, testCase => Assert.Null(testCase.RepeatIndex));
    }

    [Fact]
    public void ExpandSingle_RepeatOverTheCap_ThrowsChargingTheRepeatFactor()
    {
        var descriptor = CreateDescriptor(repeatCount: _limit, "x", "y");

        var exception = Assert.Throws<InvalidOperationException>(
            () => CombinedDataSourceExpander.ExpandSingle(descriptor, registryMaxTestCasesPerMethod: null).ToList());

        var charged = TestCaseExpansionPolicy.ApplyRepeat(2, _limit);

        Assert.Contains(charged.ToString(CultureInfo.InvariantCulture), exception.Message);
        Assert.Contains(_limit.ToString(CultureInfo.InvariantCulture), exception.Message);
    }

    [Fact]
    public void ExpandSingle_NonPositiveRepeat_IsRejected()
    {
        var descriptor = CreateDescriptor(repeatCount: 0, "x", "y");

        var exception = Assert.Throws<InvalidOperationException>(
            () => CombinedDataSourceExpander.ExpandSingle(descriptor, registryMaxTestCasesPerMethod: null).ToList());

        Assert.Contains("not positive", exception.Message);
    }

    [Fact]
    public void ExpandSingle_RepeatWithALazySource_BoundsTheDrawByTheRepeatFactor()
    {
        Assert.SkipWhen(
            _limit > MaxExercisableLimit,
            $"A configured cap of {_limit} is larger than this suite can expand.");

        const int repeatCount = 4;
        var drawn = 0;
        var descriptor = new CombinedDataSourceDescriptor
        {
            BaseId = "Tests.Combined.Repeat",
            TestClass = typeof(RepeatTarget),
            MethodName = nameof(RepeatTarget.Run),
            ParameterTypes = [typeof(object)],
            RepeatCount = repeatCount,
            ParameterSources =
            [
                new ParameterDataSource
                {
                    ParameterIndex = 0,
                    ParameterName = "only",
                    Kind = ParameterDataSourceKind.Member,
                    MemberProvider = () => Counted(_limit + 1_000, () => drawn++),
                }
            ],
        };

        Assert.Throws<InvalidOperationException>(
            () => CombinedDataSourceExpander.ExpandSingle(descriptor, registryMaxTestCasesPerMethod: null).ToList());

        var bound = (_limit / repeatCount) + 2;
        Assert.True(drawn <= bound, $"Drew {drawn} values from a source bounded at {bound}.");
    }

    private static IEnumerable<object?> Counted(int length, Action onDraw)
    {
        for (var index = 0; index < length; index++)
        {
            onDraw();
            yield return index;
        }
    }

    private static CombinedDataSourceDescriptor CreateDescriptor(int? repeatCount, params object?[] values) =>
        new()
        {
            BaseId = "Tests.Combined.Repeat",
            TestClass = typeof(RepeatTarget),
            MethodName = nameof(RepeatTarget.Run),
            ParameterTypes = [typeof(object)],
            RepeatCount = repeatCount,
            ParameterSources =
            [
                new ParameterDataSource
                {
                    ParameterIndex = 0,
                    ParameterName = "only",
                    Kind = ParameterDataSourceKind.Inline,
                    InlineValues = values,
                }
            ],
        };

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

    private sealed class RepeatTarget
    {
        public void Run(object? only) => _ = only;
    }
}
