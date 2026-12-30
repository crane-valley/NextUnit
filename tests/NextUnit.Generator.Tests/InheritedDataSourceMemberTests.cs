using NextUnit.Internal;

namespace NextUnit.Generator.Tests;

public sealed class InheritedDataSourceMemberTests
{
    [Fact]
    public void ExpandSingle_InheritedProperty_ResolvesThroughBaseChain()
    {
        var testCase = Assert.Single(Expand(nameof(RowsBase.PropertyRows)));

        Assert.Equal(new object?[] { 1, 2, 3 }, testCase.Arguments);
    }

    [Fact]
    public void ExpandSingle_InheritedMethod_ResolvesThroughBaseChain()
    {
        var testCase = Assert.Single(Expand(nameof(RowsBase.MethodRows)));

        Assert.Equal(new object?[] { 4, 5, 9 }, testCase.Arguments);
    }

    [Fact]
    public void ExpandSingle_InheritedField_ResolvesThroughBaseChain()
    {
        var testCase = Assert.Single(Expand(nameof(RowsBase.FieldRows)));

        Assert.Equal(new object?[] { 6, 7, 13 }, testCase.Arguments);
    }

    [Fact]
    public void ExpandSingle_MemberOnGrandparent_ResolvesThroughBaseChain()
    {
        var testCase = Assert.Single(Expand(nameof(RowsRoot.RootRows)));

        Assert.Equal(new object?[] { 2, 3, 5 }, testCase.Arguments);
    }

    [Fact]
    public void ExpandSingle_ShadowedMember_ResolvesMostDerived()
    {
        var testCase = Assert.Single(Expand(nameof(RowsDerived.ShadowedRows)));

        Assert.Equal(new object?[] { 8, 9, 17 }, testCase.Arguments);
    }

    [Fact]
    public void ExpandSingle_ShadowedMemberOnBaseType_ResolvesBaseDeclaration()
    {
        var descriptor = CreateDescriptor(nameof(RowsBase.ShadowedRows), typeof(RowsBase));

        var testCase = Assert.Single(
            TestDataExpander.ExpandSingle(descriptor, TestContext.Current.CancellationToken));

        Assert.Equal(new object?[] { 0, 1, 1 }, testCase.Arguments);
    }

    [Fact]
    public void ExpandSingle_DerivedTokenOverload_ReportsNotFound()
    {
        var descriptor = CreateDescriptor(nameof(TokenBase.OverloadedRows), typeof(TokenDerived));

        var exception = Assert.Throws<InvalidOperationException>(
            () => TestDataExpander.ExpandSingle(descriptor, TestContext.Current.CancellationToken).ToList());

        Xunit.Assert.Contains("not found", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpandSingle_DerivedMethodHidingInheritedProperty_ReportsNotFound()
    {
        var descriptor = CreateDescriptor(nameof(HidingBase.HiddenRows), typeof(HidingDerived));

        var exception = Assert.Throws<InvalidOperationException>(
            () => TestDataExpander.ExpandSingle(descriptor, TestContext.Current.CancellationToken).ToList());

        Xunit.Assert.Contains("not found", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpandSingle_DerivedInstanceMemberHidingBaseStatic_ReportsNotFound()
    {
        var descriptor = CreateDescriptor(nameof(HidingBase.InstanceHiddenRows), typeof(HidingDerived));

        var exception = Assert.Throws<InvalidOperationException>(
            () => TestDataExpander.ExpandSingle(descriptor, TestContext.Current.CancellationToken).ToList());

        Xunit.Assert.Contains("not found", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpandSingle_DerivedOptionalParameterOverload_ReportsNotFound()
    {
        var descriptor = CreateDescriptor(nameof(HidingBase.OptionalHiddenRows), typeof(HidingDerived));

        var exception = Assert.Throws<InvalidOperationException>(
            () => TestDataExpander.ExpandSingle(descriptor, TestContext.Current.CancellationToken).ToList());

        Xunit.Assert.Contains("not found", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpandSingle_DerivedParamsOverload_ReportsNotFound()
    {
        var descriptor = CreateDescriptor(nameof(HidingBase.ParamsHiddenRows), typeof(HidingDerived));

        var exception = Assert.Throws<InvalidOperationException>(
            () => TestDataExpander.ExpandSingle(descriptor, TestContext.Current.CancellationToken).ToList());

        Xunit.Assert.Contains("not found", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpandSingle_DerivedRequiredParameterOverload_ReportsNotFound()
    {
        var descriptor = CreateDescriptor(nameof(HidingBase.RequiredArgRows), typeof(HidingDerived));

        var exception = Assert.Throws<InvalidOperationException>(
            () => TestDataExpander.ExpandSingle(descriptor, TestContext.Current.CancellationToken).ToList());

        Xunit.Assert.Contains("not found", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpandSingle_ParameterMemberHiddenByDerivedMethod_ReportsNotFound()
    {
        var descriptor = CreateParameterDescriptor(nameof(HidingBase.HiddenValues), typeof(HidingDerived));

        var exception = Assert.Throws<InvalidOperationException>(
            () => CombinedDataSourceExpander.ExpandSingle(descriptor, registryMaxTestCasesPerMethod: null).ToList());

        // The expander wraps the lookup failure, so the reason is the inner exception.
        Xunit.Assert.Contains(
            "not found",
            exception.InnerException?.Message ?? exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ExpandSingle_InheritedParameterMember_ResolvesThroughBaseChain()
    {
        var descriptor = CreateParameterDescriptor(nameof(RowsBase.ParameterValues), typeof(RowsDerived));

        var testCases = CombinedDataSourceExpander.ExpandSingle(descriptor, registryMaxTestCasesPerMethod: null).ToList();

        Assert.Equal(
            new object?[] { 11, 12 },
            testCases.Select(static testCase => testCase.Arguments![0]).ToArray());
    }

    private static CombinedDataSourceDescriptor CreateParameterDescriptor(string memberName, Type memberType) => new()
    {
        BaseId = "Tests.Single",
        TestClass = typeof(Target),
        MethodName = nameof(Target.Single),
        ParameterTypes = [typeof(int)],
        ParameterSources =
        [
            new ParameterDataSource
            {
                ParameterIndex = 0,
                ParameterName = "value",
                Kind = ParameterDataSourceKind.Member,
                MemberName = memberName,
                MemberType = memberType
            }
        ]
    };

    private static IEnumerable<TestCaseDescriptor> Expand(string dataSourceName) =>
        TestDataExpander.ExpandSingle(
            CreateDescriptor(dataSourceName, typeof(RowsDerived)),
            TestContext.Current.CancellationToken);

    private static TestDataDescriptor CreateDescriptor(string dataSourceName, Type dataSourceType) => new()
    {
        BaseId = "Tests.Add",
        TestClass = typeof(Target),
        MethodName = nameof(Target.Add),
        DataSourceName = dataSourceName,
        DataSourceType = dataSourceType,
        ParameterTypes = [typeof(int), typeof(int), typeof(int)]
    };

    private class RowsRoot
    {
        public static IEnumerable<object[]> RootRows => [[2, 3, 5]];
    }

    private class RowsBase : RowsRoot
    {
        public static readonly IEnumerable<object[]> FieldRows = new object[][] { [6, 7, 13] };

        public static IEnumerable<object[]> PropertyRows => [[1, 2, 3]];

        public static IEnumerable<object[]> ShadowedRows => [[0, 1, 1]];

        public static IEnumerable<int> ParameterValues => [11, 12];

        public static IEnumerable<object[]> MethodRows() => [[4, 5, 9]];
    }

    private sealed class RowsDerived : RowsBase
    {
        public static new IEnumerable<object[]> ShadowedRows => [[8, 9, 17]];
    }

    private class HidingBase
    {
        public static IEnumerable<object[]> HiddenRows => [[5, 5, 10]];

        public static IEnumerable<int> HiddenValues => [21, 22];

        public static IEnumerable<object[]> InstanceHiddenRows() => [[7, 7, 14]];

        public static IEnumerable<object[]> OptionalHiddenRows() => [[1, 1, 2]];

        public static IEnumerable<object[]> ParamsHiddenRows() => [[2, 2, 4]];

        public static IEnumerable<object[]> RequiredArgRows() => [[4, 4, 8]];
    }

    private sealed class HidingDerived : HidingBase
    {
        public static new IEnumerable<object[]> HiddenRows(int count) => [[count, count, count * 2]];

        public static new IEnumerable<int> HiddenValues(int count) => [count];

        public new IEnumerable<object[]> InstanceHiddenRows() => [[8, 8, 16]];

        public static IEnumerable<object[]> OptionalHiddenRows(int count = 1) => [[count, count, count * 2]];

        public static IEnumerable<object[]> ParamsHiddenRows(params int[] counts) => [[3, 3, 6]];

        public static IEnumerable<object[]> RequiredArgRows(int count) => [[count, count, count * 2]];
    }

    private class TokenBase
    {
        public static IEnumerable<object[]> OverloadedRows() => [[3, 4, 7]];
    }

    private sealed class TokenDerived : TokenBase
    {
        public static IEnumerable<object[]> OverloadedRows(CancellationToken cancellationToken) => [[9, 9, 18]];
    }

    private sealed class Target
    {
        public void Add(int a, int b, int expected)
        {
        }

        public void Single(int value)
        {
        }
    }
}
