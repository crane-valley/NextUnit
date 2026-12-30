using NextUnit.Internal;
using Xunit;

namespace NextUnit.TestAdapter.Tests;

public sealed class VSTestCaseFactoryTests
{
    [Fact]
    public void MissingRegistry_PreservesHostIdentityWithoutCopyingPrivateMetadata()
    {
        var selected = new Microsoft.VisualStudio.TestPlatform.ObjectModel.TestCase(
            "Group.Test", new Uri(NextUnitTestExecutor.ExecutorUri), "test.dll")
        {
            Id = Guid.NewGuid(),
            DisplayName = "private name",
            CodeFilePath = "private.cs",
            LineNumber = 7
        };
        selected.Traits.Add("Category", "private group");

        var result = VSTestCaseFactory.ForUnresolvedSelection(selected);

        Assert.Equal(selected.Id, result.Id);
        Assert.Equal(selected.FullyQualifiedName, result.FullyQualifiedName);
        Assert.Equal(selected.FullyQualifiedName, result.DisplayName);
        Assert.Equal(selected.Source, result.Source);
        Assert.Empty(result.Traits);
        Assert.Null(result.CodeFilePath);
        Assert.Equal(0, result.LineNumber);
    }

    [Fact]
    public void Create_TypedRow_PreservesIdentityDisplayNameAndTraits()
    {
        var descriptor = Assert.Single(TestDataExpander.ExpandSingle(new TestDataDescriptor
        {
            BaseId = "Tests.Add",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Add),
            DataSourceName = nameof(GetRows),
            DataSourceType = typeof(VSTestCaseFactoryTests),
            ParameterTypes = [typeof(int), typeof(int), typeof(int)]
        },
        TestContext.Current.CancellationToken));

        var testCase = VSTestCaseFactory.Create(descriptor, "tests.dll");
        var traits = testCase.Traits.Select(trait => (trait.Name, trait.Value)).ToArray();

        Assert.Equal(descriptor.Id.Value, testCase.FullyQualifiedName);
        Assert.Equal("adapter row", testCase.DisplayName);
        Assert.Contains(("Category", "Adapter"), traits);
        Assert.Contains(("Tag", "Fast"), traits);
        Assert.Contains(("SkipReason", "Tracked issue"), traits);
    }

    public static IEnumerable<TestDataRow<(int A, int B, int Expected)>> GetRows()
    {
        yield return new TestDataRow<(int A, int B, int Expected)>(
            (1, 2, 3),
            displayName: "adapter row",
            categories: ["Adapter"],
            tags: ["Fast"],
            skipReason: "Tracked issue");
    }

    private sealed class Target
    {
        public void Add(int a, int b, int expected)
        {
        }
    }
}
