using NextUnit.Internal;
using Xunit;

namespace NextUnit.TestAdapter.Tests;

public sealed class NextUnitTestExecutorTests
{
    [Fact]
    public void BuildSelectedDescriptorIds_IndexesDynamicBaseIds()
    {
        var selectedIds = new[]
        {
            "Tests.Static",
            "Tests.MemberData:Rows[42]",
            "Tests.ClassData:ClassData:Source[7]",
            "Tests.Combined:Combined[3]"
        };

        var descriptorIds = NextUnitTestExecutor.BuildSelectedDescriptorIds(selectedIds);

        Assert.Contains("Tests.Static", descriptorIds);
        Assert.Contains("Tests.MemberData", descriptorIds);
        Assert.Contains("Tests.ClassData", descriptorIds);
        Assert.Contains("Tests.Combined", descriptorIds);
        Xunit.Assert.DoesNotContain("Tests.Member", descriptorIds);
        Assert.Equal(7, descriptorIds.Count);
    }

    [Fact]
    public void BuildSelectedDescriptorIds_MapsDeferredPlaceholderToItsDescriptor()
    {
        var descriptorIds = NextUnitTestExecutor.BuildSelectedDescriptorIds(
            ["Tests.Deferred:TestProject.Tests.Rows"]);

        Assert.Contains("Tests.Deferred", descriptorIds);
        Assert.Contains("Tests.Deferred:TestProject.Tests.Rows", descriptorIds);
        Assert.Equal(2, descriptorIds.Count);
    }

    [Fact]
    public void StandsForSelectedRow_PlaceholderOfASelectedRow_IsRetained()
    {
        var placeholder = CreateDeferredPlaceholder();
        var selected = NextUnitTestExecutor.BuildSelectedRowGroupIds([$"{placeholder.Id.Value}[1]"]);

        Assert.True(NextUnitTestExecutor.StandsForSelectedRow(placeholder, selected));
    }

    [Fact]
    public void StandsForSelectedRow_PlaceholderOfAnUnrelatedSelection_IsNotRetained()
    {
        var placeholder = CreateDeferredPlaceholder();
        var selected = NextUnitTestExecutor.BuildSelectedRowGroupIds(
        [
            "Tests.Other:TestProject.Tests.OtherRows[0]",

            // Shares the placeholder ID as a prefix but belongs to a different data source.
            $"{placeholder.Id.Value}Extra[0]"
        ]);

        Assert.False(NextUnitTestExecutor.StandsForSelectedRow(placeholder, selected));
    }

    [Fact]
    public void StandsForSelectedRow_OrdinaryTestCase_IsNotRetained()
    {
        var testCase = new TestCaseDescriptor
        {
            Id = new TestCaseId("Tests.Ordinary"),
            DisplayName = "Ordinary"
        };
        var selected = NextUnitTestExecutor.BuildSelectedRowGroupIds(["Tests.Ordinary[0]"]);

        Assert.False(NextUnitTestExecutor.StandsForSelectedRow(testCase, selected));
    }

    [Fact]
    public void BuildSelectedRowGroupIds_IgnoresIdsWithoutARowIndex()
    {
        var groupIds = NextUnitTestExecutor.BuildSelectedRowGroupIds(
        [
            "Tests.Static",
            "Tests.Deferred:TestProject.Tests.Rows",
            "Tests.Repeat#1",
            "[0]"
        ]);

        Assert.Empty(groupIds);
    }

    [Fact]
    public void BuildSelectedRowGroupIds_DropsTheRepeatSuffixBeforeTheRowIndex()
    {
        var groupIds = NextUnitTestExecutor.BuildSelectedRowGroupIds(
        [
            "Tests.Deferred:TestProject.Tests.Rows[0]#0",
            "Tests.Deferred:TestProject.Tests.Rows[12]#3"
        ]);

        Assert.Equal("Tests.Deferred:TestProject.Tests.Rows", Assert.Single(groupIds));
    }

    [Fact]
    public void BuildSelectedRowGroupIds_KeepsANonNumericHashSuffix()
    {
        var groupIds = NextUnitTestExecutor.BuildSelectedRowGroupIds(
            ["Tests.Deferred:TestProject.Tests.Rows[0]#a"]);

        Assert.Empty(groupIds);
    }

    [Fact]
    public void StandsForSelectedRow_PlaceholderOfASelectedRepeatedRow_IsRetained()
    {
        var placeholder = CreateDeferredPlaceholder();
        var selected = NextUnitTestExecutor.BuildSelectedRowGroupIds([$"{placeholder.Id.Value}[3]#1"]);

        Assert.True(NextUnitTestExecutor.StandsForSelectedRow(placeholder, selected));
    }

    [Fact]
    public void BuildSelectedRowGroupIds_DropsTheRowIndexSuffix()
    {
        var groupIds = NextUnitTestExecutor.BuildSelectedRowGroupIds(
        [
            "Tests.Deferred:TestProject.Tests.Rows[0]",
            "Tests.Deferred:TestProject.Tests.Rows[12]"
        ]);

        Assert.Equal("Tests.Deferred:TestProject.Tests.Rows", Assert.Single(groupIds));
    }

    private static TestCaseDescriptor CreateDeferredPlaceholder() =>
        TestDataExpander.ExpandSingle(
            new TestDataDescriptor
            {
                BaseId = "Tests.Deferred",
                DisplayName = "Deferred",
                TestClass = typeof(DeferredTarget),
                MethodName = nameof(DeferredTarget.Run),
                DataSourceName = "Rows",
                DataSourceType = typeof(NextUnitTestExecutorTests),
                DeferredEnumeration = true,
                DataSourceProvider = static () => Array.Empty<object[]>()
            },
            CancellationToken.None).Single();

    private sealed class DeferredTarget
    {
        public void Run(int value)
        {
        }
    }
}
