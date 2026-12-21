using System.Collections;
using NextUnit.Internal;

namespace NextUnit.Generator.Tests;

/// <summary>
/// Covers the runtime half of a synchronous <c>[TestData]</c> source that offers more than one row
/// type: the descriptors here are built by hand exactly as the generator emits them, so the adapter
/// and the expander are exercised without going through a full generator run.
/// </summary>
public sealed class SyncTestDataAdapterTests
{
    /// <summary>
    /// The arm named at the call site is the arm the run reads, which is the point of the adapter.
    /// </summary>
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

    /// <summary>
    /// The same source read the way the provider used to hand it over, pinning what the adapter
    /// changes: the runtime holds the value as <c>object</c> and reads it back as a non-generic
    /// <c>IEnumerable</c>, which dispatches to whatever the source type mapped that interface to --
    /// here the arm nothing validated.
    /// </summary>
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

    /// <summary>
    /// The wrapper stays lazy. Deferred enumeration and the per-row cancellation checks both depend
    /// on the source being read one row at a time, after the provider has already returned.
    /// </summary>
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

    /// <summary>
    /// Implements the element interface twice, with a third, non-generic implementation that agrees
    /// with the untyped arm -- the arm a runtime that reads through <c>IEnumerable</c> gets.
    /// </summary>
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

    /// <summary>
    /// Counts the enumerators handed out, so a wrapper that read the source eagerly would show up.
    /// </summary>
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
