using System.Collections;
using NextUnit.Internal;

namespace NextUnit.Generator.Tests;

public sealed class TaskDataSourceAdapterTests
{
    [Fact]
    public async Task ExpandAsync_SourceWithTwoArms_ReadsTheNamedArmAsync()
    {
        var descriptor = CreateDescriptor(
            static ct => AsyncDataSourceAdapter.FromTaskAsync(
                Task.FromResult(new DualRows()),
                static rows => DataSourceAdapter.FromEnumerable<TestDataRow<int>>(rows),
                ct));

        var testCases = await TestDataExpander.ExpandAsync(
            [descriptor],
            TestContext.Current.CancellationToken);

        var testCase = Assert.Single(testCases);
        Assert.Equal(new object?[] { TypedArmValue }, testCase.Arguments);
    }

    [Fact]
    public async Task ExpandAsync_SourceWithTwoArms_ReadUntyped_ReadsTheNonGenericArmAsync()
    {
        var descriptor = CreateDescriptor(
            static ct => AsyncDataSourceAdapter.FromTaskAsync(Task.FromResult(new DualRows()), ct));

        var testCases = await TestDataExpander.ExpandAsync(
            [descriptor],
            TestContext.Current.CancellationToken);

        var testCase = Assert.Single(testCases);
        Assert.Equal(new object?[] { UntypedArmValue }, testCase.Arguments);
    }

    [Fact]
    public async Task ExpandAsync_ConverterReturningNull_ReportsTheNullCollectionAsync()
    {
        var descriptor = CreateDescriptor(
            static ct => AsyncDataSourceAdapter.FromTaskAsync(
                Task.FromResult(new DualRows()),
                static _ => null,
                ct));

        var exception = await Xunit.Assert.ThrowsAsync<InvalidOperationException>(
            async () => await TestDataExpander.ExpandAsync(
                [descriptor],
                TestContext.Current.CancellationToken));

        Xunit.Assert.Contains("null collection", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FromTaskAsync_NullConverter_ThrowsOnTheFirstMoveAsync()
    {
        var rows = AsyncDataSourceAdapter.FromTaskAsync(
            Task.FromResult(new DualRows()),
            reader: null!,
            TestContext.Current.CancellationToken);

        await Xunit.Assert.ThrowsAsync<ArgumentNullException>(async () =>
        {
            await foreach (var row in rows)
            {
                Assert.Null(row);
            }
        });
    }

    private const int UntypedArmValue = 1;
    private const int TypedArmValue = 2;

    private static TestDataDescriptor CreateDescriptor(AsyncDataSourceProviderDelegate provider) => new()
    {
        BaseId = "Tests.Echo",
        TestClass = typeof(Target),
        MethodName = nameof(Target.Echo),
        DataSourceName = "Rows",
        DataSourceType = typeof(TaskDataSourceAdapterTests),
        ParameterTypes = [typeof(int)],
        AsyncDataSourceProvider = provider
    };

    private sealed class Target
    {
        public void Echo(int value)
        {
        }
    }

    private sealed class DualRows : IEnumerable<object[]>, IEnumerable<TestDataRow<int>>
    {
        IEnumerator<object[]> IEnumerable<object[]>.GetEnumerator() => Untyped().GetEnumerator();

        IEnumerator<TestDataRow<int>> IEnumerable<TestDataRow<int>>.GetEnumerator() => Typed().GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => Untyped().GetEnumerator();

        private static IEnumerable<object[]> Untyped()
        {
            yield return [UntypedArmValue];
        }

        private static IEnumerable<TestDataRow<int>> Typed()
        {
            yield return new TestDataRow<int>(TypedArmValue);
        }
    }
}
