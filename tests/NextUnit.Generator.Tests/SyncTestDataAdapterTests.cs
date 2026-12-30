using System.Collections;
using NextUnit.Internal;

namespace NextUnit.Generator.Tests;

public sealed class SyncTestDataAdapterTests
{
    [Fact]
    public void Expand_SourceWithTwoArms_ReadsTheNamedArm()
    {
        var descriptor = CreateDescriptor(
            static () => DataSourceAdapter.FromEnumerable<TestDataRow<int>>(new DualRows()));

        var testCases = TestDataExpander
            .ExpandSingle(descriptor, TestContext.Current.CancellationToken)
            .ToArray();

        var testCase = Assert.Single(testCases);
        Assert.Equal(new object?[] { TypedArmValue }, testCase.Arguments);
    }

    [Fact]
    public void Expand_SourceWithTwoArms_ReadUntyped_ReadsTheNonGenericArm()
    {
        var descriptor = CreateDescriptor(static () => (object?)new DualRows());

        var testCases = TestDataExpander
            .ExpandSingle(descriptor, TestContext.Current.CancellationToken)
            .ToArray();

        var testCase = Assert.Single(testCases);
        Assert.Equal(new object?[] { UntypedArmValue }, testCase.Arguments);
    }

    public static IEnumerable<object[]> Rows() => throw new Exception("Provider called twice.");

    [Fact]
    public void Expand_NullSource_DoesNotReadTheMemberAgain()
    {
        Assert.Null(DataSourceAdapter.FromEnumerable<object[]>(null));

        var descriptor = CreateDescriptor(static () => DataSourceAdapter.FromEnumerable<object[]>(null));

        var exception = Assert.Throws<InvalidOperationException>(
            () => TestDataExpander.ExpandSingle(descriptor, TestContext.Current.CancellationToken).ToArray());

        Xunit.Assert.Contains("returned null", exception.Message, StringComparison.Ordinal);
        Xunit.Assert.Contains(nameof(Rows), exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FromEnumerable_DoesNotReadTheSourceUntilItIsEnumerated()
    {
        var source = new CountingRows();

        var rows = DataSourceAdapter.FromEnumerable<object[]>(source);

        Assert.NotNull(rows);
        Assert.Equal(0, source.EnumeratorRequests);

        using var enumerator = rows!.GetEnumerator();
        Assert.True(enumerator.MoveNext());
        Assert.Equal(1, source.EnumeratorRequests);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task InvalidRowSize_DoesNotInvokeTestAsync(int count)
    {
        var descriptor = new TestDataDescriptor
        {
            BaseId = "Tests.Data",
            MethodName = "Data",
            DataSourceName = "Rows",
            ParameterTypes = [typeof(int), typeof(CancellationToken)],
            TestMethodWithArguments = (_, _, _) => Task.CompletedTask,
            DataSourceProvider = () => new[] { new object[count] }
        };
        var test = Assert.Single(TestDataExpander.ExpandSingle(descriptor));
        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            test.TestMethodWithArguments!(null!, test.Arguments!, default));
        Assert.Contains("expects 1", error.Message);
        Assert.Contains($"row 0 provided {count}", error.Message);
    }

    [Fact]
    public void RowAndDisposalFailuresArePreserved()
    {
        var error = Assert.Throws<AggregateException>(() => TestDataExpander.ReadRows(new BrokenRows(), default).ToList());
        Assert.Equal("move", error.InnerExceptions[0].Message);
        Assert.Equal("dispose", error.InnerExceptions[1].Message);
    }

    [Fact]
    public async Task FailedUnsharedReaderHasAnOwnerAsync()
    {
        var store = new SharedInstanceStore();
        var resource = new Resource();
        var descriptor = new ClassDataSourceDescriptor
        {
            DataSourceTypes = [typeof(Resource)],
            DataSourceFactories = [() => resource],
            DataSourceRowReaders = [_ => throw new Exception("read")]
        };
        Assert.Throws<InvalidOperationException>(() => ClassDataSourceExpander.ExpandSingle(descriptor, null, store).ToArray());
        await store.DisposeAllAsync();
        await store.DisposeAllAsync();
        Assert.Equal(1, resource.Disposals);
    }

    [Fact]
    public void NamesSurviveCyclesAndOrdinaryFormattingErrors()
    {
        var cycle = new object[1];
        cycle[0] = cycle;
        Assert.Equal("[...]", DisplayNameBuilder.FormatArgument(cycle));
        Assert.Equal("<error>", DisplayNameBuilder.FormatArgument(new BadText()));
        Assert.Equal("Data", DisplayNameBuilder.Build("Data", null, typeof(BadFormatter), typeof(Target), [], 0));
        var error = Assert.Throws<System.Reflection.TargetInvocationException>(() =>
            DisplayNameBuilder.Build("Data", null, typeof(FatalFormatter), typeof(Target), [], 0));
        Xunit.Assert.IsType<OutOfMemoryException>(error.InnerException);
    }

    private sealed class Resource : IAsyncDisposable
    {
        public int Disposals { get; private set; }

        public ValueTask DisposeAsync()
        {
            Disposals++;
            return default;
        }
    }

    private sealed class BrokenRows : IEnumerable, IEnumerator, IDisposable
    {
        public IEnumerator GetEnumerator() => this;
        public object Current => 0;
        public void Reset() => throw new NotSupportedException();
        public bool MoveNext() => throw new Exception("move");
        public void Dispose() => throw new Exception("dispose");
    }

    private sealed class BadText
    {
        public override string ToString() => throw new FormatException();
    }

    private sealed class BadFormatter : IDisplayNameFormatter
    {
        public string Format(DisplayNameContext context) => throw new FormatException();
    }

    private sealed class FatalFormatter : IDisplayNameFormatter
    {
        public FatalFormatter() => throw new OutOfMemoryException("synthetic");
        public string Format(DisplayNameContext context) => context.MethodName;
    }

    private const int UntypedArmValue = 1;
    private const int TypedArmValue = 2;

    private static TestDataDescriptor CreateDescriptor(DataSourceProviderDelegate provider) => new()
    {
        BaseId = "Tests.Echo",
        TestClass = typeof(Target),
        MethodName = nameof(Target.Echo),
        DataSourceName = "Rows",
        DataSourceType = typeof(SyncTestDataAdapterTests),
        ParameterTypes = [typeof(int)],
        DataSourceProvider = provider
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

    private sealed class CountingRows : IEnumerable<object[]>
    {
        public int EnumeratorRequests { get; private set; }

        public IEnumerator<object[]> GetEnumerator()
        {
            EnumeratorRequests++;
            return Rows().GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private static IEnumerable<object[]> Rows()
        {
            yield return [UntypedArmValue];
        }
    }
}
