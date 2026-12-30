using System.Globalization;
using NextUnit.Internal;
using NextUnit.Shared;

namespace NextUnit.Generator.Tests;

public sealed class CombinedDataSourceExpansionLimitTests
{
    private const int MaxExercisableLimit = 1_000_000;

    private static readonly int _limit = TestCaseExpansionLimits.ResolveFromEnvironment(registryBaseline: null);

    private static readonly int _overLimitCubeRoot = SmallestCubeRootAbove(_limit);

    // Saturated, because a wrapped length would be negative and Take would yield nothing.
    private static readonly int _oversizedSourceLength =
        _limit > int.MaxValue - 1_000 ? int.MaxValue : _limit + 1_000;

    [Fact]
    public void ExpandSingle_AboveTheLimit_Throws()
    {
        Assert.SkipWhen(
            _limit > MaxExercisableLimit,
            $"A configured cap of {_limit} is larger than this suite can expand.");

        var descriptor = CreateDescriptor(parameterCount: 3, valuesPerParameter: _overLimitCubeRoot);

        var exception = Assert.Throws<InvalidOperationException>(
            () => CombinedDataSourceExpander.ExpandSingle(descriptor, registryMaxTestCasesPerMethod: null).ToList());

        var expected = (long)_overLimitCubeRoot * _overLimitCubeRoot * _overLimitCubeRoot;
        Assert.Contains(expected.ToString(CultureInfo.InvariantCulture), exception.Message);
        Assert.Contains(_limit.ToString(CultureInfo.InvariantCulture), exception.Message);

        Assert.Contains(TestCaseExpansionLimits.EnvironmentVariableName, exception.Message);
    }

    [Fact]
    public void ExpandSingle_AboveTheLimit_DoesNotTruncate()
    {
        Assert.SkipWhen(
            _limit > MaxExercisableLimit,
            $"A configured cap of {_limit} is larger than this suite can expand.");

        var descriptor = CreateDescriptor(parameterCount: 3, valuesPerParameter: _overLimitCubeRoot);

        Assert.Throws<InvalidOperationException>(
            () => CombinedDataSourceExpander.ExpandSingle(descriptor, registryMaxTestCasesPerMethod: null).First());
    }

    [Fact]
    public void ExpandSingle_WithinTheLimit_Expands()
    {
        Assert.SkipWhen(
            _limit > MaxExercisableLimit,
            $"A configured cap of {_limit} is larger than this suite can expand.");

        var perParameter = _overLimitCubeRoot - 1;
        var descriptor = CreateDescriptor(parameterCount: 3, valuesPerParameter: perParameter);

        Assert.Equal(
            perParameter * perParameter * perParameter,
            CombinedDataSourceExpander.ExpandSingle(descriptor, registryMaxTestCasesPerMethod: null).Count());
    }

    [Fact]
    public void ExpandSingle_LazySourceLongerThanTheLimit_StopsDrawingAtTheCap()
    {
        Assert.SkipWhen(
            _limit > MaxExercisableLimit,
            $"A configured cap of {_limit} is larger than this suite can expand.");

        var drawn = 0;
        var descriptor = CreateDescriptor(new ParameterDataSource
        {
            ParameterIndex = 0,
            ParameterName = "p0",
            Kind = ParameterDataSourceKind.Member,
            MemberProvider = () => Counted(_oversizedSourceLength, () => drawn++),
        });

        var exception = Assert.Throws<InvalidOperationException>(
            () => CombinedDataSourceExpander.ExpandSingle(descriptor, registryMaxTestCasesPerMethod: null).ToList());

        var bound = (long)_limit + 2;
        Assert.True(drawn <= bound, $"Drew {drawn} values from a source bounded at {bound}.");

        Assert.Contains("more than", exception.Message);
        Assert.False(
            exception.Message.Contains(
                _oversizedSourceLength.ToString(CultureInfo.InvariantCulture),
                StringComparison.Ordinal),
            $"The message claims a count the expander never computed: {exception.Message}");
    }

    [Fact]
    public void ExpandSingle_ManyOversizedSources_DrawsNoMoreThanTheLimitInTotal()
    {
        Assert.SkipWhen(
            _limit > MaxExercisableLimit,
            $"A configured cap of {_limit} is larger than this suite can expand.");

        const int sourceCount = 5;
        var drawn = 0;
        var descriptor = CreateDescriptor(Enumerable.Range(0, sourceCount)
            .Select(parameterIndex => new ParameterDataSource
            {
                ParameterIndex = parameterIndex,
                ParameterName = $"p{parameterIndex}",
                Kind = ParameterDataSourceKind.Member,
                MemberProvider = () => Counted(_oversizedSourceLength, () => drawn++),
            })
            .ToArray());

        Assert.Throws<InvalidOperationException>(
            () => CombinedDataSourceExpander.ExpandSingle(descriptor, registryMaxTestCasesPerMethod: null).ToList());

        var bound = (long)_limit + (2 * sourceCount);
        Assert.True(
            drawn <= bound,
            $"Drew {drawn} values across {sourceCount} sources, bounded at {bound}.");
    }

    [Fact]
    public void ExpandSingle_EmptySourceBeforeAnOversizedOne_ExpandsToNothing()
    {
        Assert.SkipWhen(
            _limit > MaxExercisableLimit,
            $"A configured cap of {_limit} is larger than this suite can expand.");

        var descriptor = CreateDescriptor(
            new ParameterDataSource
            {
                ParameterIndex = 0,
                ParameterName = "p0",
                Kind = ParameterDataSourceKind.Inline,
                InlineValues = [],
            },
            new ParameterDataSource
            {
                ParameterIndex = 1,
                ParameterName = "p1",
                Kind = ParameterDataSourceKind.Member,
                MemberProvider = () => Counted(_oversizedSourceLength, static () => { }),
            });

        Assert.Empty(CombinedDataSourceExpander.ExpandSingle(descriptor, registryMaxTestCasesPerMethod: null));
    }

    [Fact]
    public void ExpandSingle_EmptySourceBesideAnOversizedOne_ExpandsToNothing()
    {
        Assert.SkipWhen(
            _limit > MaxExercisableLimit,
            $"A configured cap of {_limit} is larger than this suite can expand.");

        var descriptor = CreateDescriptor(
            new ParameterDataSource
            {
                ParameterIndex = 0,
                ParameterName = "p0",
                Kind = ParameterDataSourceKind.Member,
                MemberProvider = () => Counted(_oversizedSourceLength, static () => { }),
            },
            new ParameterDataSource
            {
                ParameterIndex = 1,
                ParameterName = "p1",
                Kind = ParameterDataSourceKind.Inline,
                InlineValues = [],
            });

        Assert.Empty(CombinedDataSourceExpander.ExpandSingle(descriptor, registryMaxTestCasesPerMethod: null));
    }

    [Fact]
    public void ExpandSingle_EmptySource_ExpandsToNothing()
    {
        var descriptor = CreateDescriptor(parameterCount: 1, valuesPerParameter: 0);

        Assert.Empty(CombinedDataSourceExpander.ExpandSingle(descriptor, registryMaxTestCasesPerMethod: null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void TryResolve_UnsetOverride_UsesTheDefault(string? value)
    {
        Assert.True(TestCaseExpansionPolicy.TryResolve(value, out var cap));
        Assert.Equal(TestCaseExpansionPolicy.DefaultMaxTestCasesPerMethod, cap);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("not-a-number")]
    [InlineData("100O")]
    [InlineData("2147483648")]
    public void TryResolve_UnusableOverride_IsRefused(string value)
    {
        Assert.False(TestCaseExpansionPolicy.TryResolve(value, out var cap));
        Assert.Equal(TestCaseExpansionPolicy.DefaultMaxTestCasesPerMethod, cap);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("50", 50)]
    [InlineData("2147483647", int.MaxValue)]
    public void TryResolve_PositiveOverride_IsHonored(string value, int expected)
    {
        Assert.True(TestCaseExpansionPolicy.TryResolve(value, out var cap));
        Assert.Equal(expected, cap);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Resolve_UnsetEnvironmentValue_UsesTheDefault(string? value)
    {
        Assert.Equal(TestCaseExpansionPolicy.DefaultMaxTestCasesPerMethod, TestCaseExpansionLimits.Resolve(value, registryBaseline: null));
    }

    [Fact]
    public void Resolve_UsableEnvironmentValue_IsHonored()
    {
        Assert.Equal(50, TestCaseExpansionLimits.Resolve("50", registryBaseline: null));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("100O")]
    public void Resolve_UnusableEnvironmentValue_Throws(string value)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => TestCaseExpansionLimits.Resolve(value, registryBaseline: null));

        Assert.Contains(TestCaseExpansionLimits.EnvironmentVariableName, exception.Message);
        Assert.Contains(value, exception.Message);
    }

    // Stepped, because rounding makes the cube root of a large limit unreliable near an integer.
    private static int SmallestCubeRootAbove(int limit)
    {
        var candidate = Math.Max((int)Math.Cbrt(limit) - 1, 1);

        while ((long)candidate * candidate * candidate <= limit)
        {
            candidate++;
        }

        return candidate;
    }

    private static IEnumerable<object?> Counted(int length, Action onDraw)
    {
        for (var index = 0; index < length; index++)
        {
            onDraw();
            yield return index;
        }
    }

    private static CombinedDataSourceDescriptor CreateDescriptor(int parameterCount, int valuesPerParameter) =>
        CreateDescriptor(Enumerable.Range(0, parameterCount)
            .Select(parameterIndex => new ParameterDataSource
            {
                ParameterIndex = parameterIndex,
                ParameterName = $"p{parameterIndex}",
                Kind = ParameterDataSourceKind.Inline,
                InlineValues = Enumerable.Range(0, valuesPerParameter).Cast<object?>().ToArray(),
            })
            .ToArray());

    private static CombinedDataSourceDescriptor CreateDescriptor(params ParameterDataSource[] sources) =>
        new()
        {
            BaseId = "Tests.ExpansionLimit.Combined",
            TestClass = typeof(ExpansionTarget),
            MethodName = nameof(ExpansionTarget.Run),
            ParameterTypes = Enumerable.Repeat(typeof(int), sources.Length).ToArray(),
            ParameterSources = sources,
        };

    private sealed class ExpansionTarget
    {
        public void Run(int first, int second, int third) => _ = first + second + third;

        public void Run(int first, int second) => _ = first + second;

        public void Run(int only) => _ = only;
    }
}
