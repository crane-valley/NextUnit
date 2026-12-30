using System.Runtime.CompilerServices;
using NextUnit.Internal;

namespace NextUnit.Generator.Tests;

public sealed class DeferredTestDataExpanderTests
{
    [Fact]
    public async Task ExpandAsync_DeferredSource_ProducesOnePlaceholderAsync()
    {
        var invocations = 0;
        var descriptor = CreateDeferredDescriptor(() => invocations++);

        var testCases = await TestDataExpander.ExpandAsync(
            [descriptor],
            TestContext.Current.CancellationToken);

        var placeholder = Assert.Single(testCases);
        Assert.Equal(0, invocations);
        Assert.Equal(
            $"Tests.Add:{typeof(DeferredTestDataExpanderTests).FullName}.{nameof(Rows)}",
            placeholder.Id.Value);
        Assert.Same(descriptor, placeholder.DeferredDataSource);
    }

    [Fact]
    public async Task ExpandAsync_DeferredPlaceholderId_MapsBackToBaseIdAsync()
    {
        var testCases = await TestDataExpander.ExpandAsync(
            [CreateDeferredDescriptor()],
            TestContext.Current.CancellationToken);

        var placeholderId = testCases[0].Id.Value;
        Assert.Equal("Tests.Add", placeholderId[..placeholderId.IndexOf(':', StringComparison.Ordinal)]);
    }

    [Fact]
    public async Task ExpandDeferredAsync_RowIds_DifferFromPlaceholderIdAsync()
    {
        var descriptor = CreateDeferredDescriptor();
        var cancellationToken = TestContext.Current.CancellationToken;

        var placeholder = (await TestDataExpander.ExpandAsync([descriptor], cancellationToken))[0];
        var rows = await TestDataExpander.ExpandDeferredAsync(descriptor, cancellationToken);

        Assert.DoesNotContain(rows, row => row.Id.Value == placeholder.Id.Value);
        Assert.Equal($"{placeholder.Id.Value}[0]", rows[0].Id.Value);
    }

    [Fact]
    public async Task ExpandAsync_DeferredPlaceholder_CarriesNoInvokerOrArgumentsAsync()
    {
        var testCases = await TestDataExpander.ExpandAsync(
            [CreateDeferredDescriptor()],
            TestContext.Current.CancellationToken);

        var placeholder = testCases[0];
        Assert.Null(placeholder.TestMethod);
        Assert.Null(placeholder.TestMethodWithArguments);
        Assert.Null(placeholder.Arguments);
    }

    [Fact]
    public async Task ExpandAsync_DeferredPlaceholder_KeepsMethodMetadataAsync()
    {
        var testCases = await TestDataExpander.ExpandAsync(
            [CreateDeferredDescriptor()],
            TestContext.Current.CancellationToken);

        var placeholder = testCases[0];
        Assert.Equal($"Add (deferred data source: {nameof(Rows)})", placeholder.DisplayName);
        Assert.Equal(new[] { "Method" }, placeholder.Categories);
        Assert.Equal(new[] { "Fast" }, placeholder.Tags);
    }

    [Fact]
    public void Expand_DeferredSource_DoesNotInvokeTheMember()
    {
        var invocations = 0;

        var testCases = TestDataExpander
            .Expand([CreateDeferredDescriptor(() => invocations++)], CancellationToken.None)
            .ToList();

        Assert.Single(testCases);
        Assert.Equal(0, invocations);
    }

    [Fact]
    public void ExpandSingle_DeferredSource_DoesNotInvokeTheMember()
    {
        var invocations = 0;

        var testCases = TestDataExpander
            .ExpandSingle(CreateDeferredDescriptor(() => invocations++), CancellationToken.None)
            .ToList();

        Assert.Single(testCases);
        Assert.Equal(0, invocations);
    }

    [Fact]
    public async Task ExpandDeferredAsync_SyncSource_ProducesOneTestCasePerRowAsync()
    {
        var invocations = 0;

        var testCases = await TestDataExpander.ExpandDeferredAsync(
            CreateDeferredDescriptor(() => invocations++),
            TestContext.Current.CancellationToken);

        Assert.Equal(1, invocations);
        Assert.Equal(2, testCases.Count);
        Assert.Equal(new object?[] { 1, 2, 3 }, testCases[0].Arguments);
        Assert.Equal(new object?[] { 4, 5, 9 }, testCases[1].Arguments);
        Assert.All(testCases, testCase => Assert.Null(testCase.DeferredDataSource));
    }

    [Fact]
    public async Task ExpandDeferredAsync_AsyncSource_ProducesOneTestCasePerRowAsync()
    {
        var descriptor = new TestDataDescriptor
        {
            BaseId = "Tests.Add",
            DisplayName = "Add",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Add),
            DataSourceName = nameof(StreamRowsAsync),
            DataSourceType = typeof(DeferredTestDataExpanderTests),
            ParameterTypes = [typeof(int), typeof(int), typeof(int)],
            DeferredEnumeration = true,
            AsyncDataSourceProvider = static ct =>
                AsyncDataSourceAdapter.FromAsyncEnumerableAsync(StreamRowsAsync(ct), ct)
        };

        var testCases = await TestDataExpander.ExpandDeferredAsync(
            descriptor,
            TestContext.Current.CancellationToken);

        Assert.Equal(2, testCases.Count);
        Assert.Equal(new object?[] { 1, 2, 3 }, testCases[0].Arguments);
    }

    [Fact]
    public async Task ExpandDeferredAsync_CancelledToken_ThrowsOperationCanceledAsync()
    {
        var descriptor = new TestDataDescriptor
        {
            BaseId = "Tests.Add",
            DisplayName = "Add",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Add),
            DataSourceName = nameof(StreamRowsAsync),
            DataSourceType = typeof(DeferredTestDataExpanderTests),
            ParameterTypes = [typeof(int), typeof(int), typeof(int)],
            DeferredEnumeration = true,
            AsyncDataSourceProvider = static ct =>
                AsyncDataSourceAdapter.FromAsyncEnumerableAsync(StreamRowsAsync(ct), ct)
        };

        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Xunit.Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await TestDataExpander.ExpandDeferredAsync(descriptor, cancellation.Token));
    }

    [Fact]
    public async Task ExpandDeferredAsync_SyncSourceWithCancelledToken_DoesNotInvokeTheMemberAsync()
    {
        var invocations = 0;
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Xunit.Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await TestDataExpander.ExpandDeferredAsync(
                CreateDeferredDescriptor(() => invocations++),
                cancellation.Token));

        Assert.Equal(0, invocations);
    }

    [Fact]
    public async Task ExpandDeferredAsync_SyncSourceCancelledMidEnumeration_StopsEarlyAsync()
    {
        using var cancellation = new CancellationTokenSource();
        var rowsYielded = 0;

        var descriptor = new TestDataDescriptor
        {
            BaseId = "Tests.Add",
            DisplayName = "Add",
            TestClass = typeof(Target),
            MethodName = nameof(Target.Add),
            DataSourceName = "EndlessRows",
            DataSourceType = typeof(DeferredTestDataExpanderTests),
            ParameterTypes = [typeof(int), typeof(int), typeof(int)],
            DeferredEnumeration = true,
            DataSourceProvider = () => EndlessRows(cancellation, () => rowsYielded++)
        };

        await Xunit.Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await TestDataExpander.ExpandDeferredAsync(descriptor, cancellation.Token));

        Assert.True(rowsYielded < 100, $"Enumeration continued for {rowsYielded} rows after cancellation.");
    }

    [Fact]
    public async Task ExpandAsync_MixedDescriptors_DefersOnlyTheOptedInSourceAsync()
    {
        var deferredInvocations = 0;
        var eagerInvocations = 0;

        var testCases = await TestDataExpander.ExpandAsync(
            [
                CreateDeferredDescriptor(() => deferredInvocations++),
                CreateEagerDescriptor(() => eagerInvocations++)
            ],
            TestContext.Current.CancellationToken);

        Assert.Equal(0, deferredInvocations);
        Assert.Equal(1, eagerInvocations);
        Assert.Equal(3, testCases.Count);
        Assert.Single(testCases, testCase => testCase.DeferredDataSource is not null);
    }

    private static TestDataDescriptor CreateDeferredDescriptor(Action? onInvoke = null) =>
        CreateDescriptor(deferred: true, onInvoke);

    private static TestDataDescriptor CreateEagerDescriptor(Action? onInvoke = null) =>
        CreateDescriptor(deferred: false, onInvoke);

    private static TestDataDescriptor CreateDescriptor(bool deferred, Action? onInvoke) => new()
    {
        BaseId = "Tests.Add",
        DisplayName = "Add",
        TestClass = typeof(Target),
        MethodName = nameof(Target.Add),
        DataSourceName = nameof(Rows),
        DataSourceType = typeof(DeferredTestDataExpanderTests),
        ParameterTypes = [typeof(int), typeof(int), typeof(int)],
        Categories = ["Method"],
        Tags = ["Fast"],
        DeferredEnumeration = deferred,
        DataSourceProvider = () =>
        {
            onInvoke?.Invoke();
            return Rows();
        }
    };

    private static IEnumerable<object[]> Rows()
    {
        yield return [1, 2, 3];
        yield return [4, 5, 9];
    }

    private static IEnumerable<object[]> EndlessRows(CancellationTokenSource cancellation, Action onRow)
    {
        for (var index = 0; ; index++)
        {
            if (index == 2)
            {
                cancellation.Cancel();
            }

            onRow();
            yield return [index, index, index * 2];
        }
    }

    private static async IAsyncEnumerable<object[]> StreamRowsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        yield return [1, 2, 3];
        yield return [4, 5, 9];
    }

    private sealed class Target
    {
        public void Add(int a, int b, int expected)
        {
        }
    }
}
