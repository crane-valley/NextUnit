using System.Collections;
using NextUnit.Internal;

namespace NextUnit.Generator.Tests;

public sealed class RowOwnershipTests
{
    [Theory]
    [InlineData(false, SharedType.None)]
    [InlineData(true, SharedType.None)]
    [InlineData(false, SharedType.PerSession)]
    [InlineData(true, SharedType.PerSession)]
    public async Task ClassRowsBorrowTheirOwnEnumeratorUntilTheStoreClosesAsync(bool typed, SharedType sharing)
    {
        var store = new SharedInstanceStore();
        var source = new Rows();
        var descriptor = new ClassDataSourceDescriptor
        {
            DataSourceTypes = [typeof(Rows)],
            DataSourceFactories = [() => source],
            SharedType = sharing,
            DataSourceRowReaders = typed ? [item => DataSourceAdapter.FromEnumerable((Rows)item)] : [],
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask
        };

        var test = Assert.Single(ClassDataSourceExpander.ExpandSingle(descriptor, null, store).ToList());
        Assert.Same(source, Assert.Single(test.Arguments!));
        Assert.Equal(0, source.Disposals);
        await store.DisposeAllAsync();
        Assert.Equal(1, source.Disposals);
    }

    [Fact]
    public async Task CombinedRowsKeepTheirClassEnumeratorAliveAsync()
    {
        var source = new Rows();
        var store = new SharedInstanceStore();
        var descriptor = new CombinedDataSourceDescriptor
        {
            ParameterSources = [new ParameterDataSource
            {
                Kind = ParameterDataSourceKind.Class,
                ClassDataSourceType = typeof(Rows),
                ClassDataSourceFactory = () => source
            }],
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask
        };
        Assert.Single(CombinedDataSourceExpander.ExpandSingle(descriptor, null, store).ToList());
        Assert.Equal(0, source.Disposals);
        await store.DisposeAllAsync();
        Assert.Equal(1, source.Disposals);
    }

    [Fact]
    public void TypedAdapterForwardsReadAndDisposalFailuresSeparately()
    {
        var source = new Rows { Fail = true };
        var rows = DataSourceAdapter.FromEnumerable(source)!;
        var error = Assert.Throws<AggregateException>(() => TestDataExpander.ReadRows(rows, default).ToList());
        Assert.Equal("read", error.InnerExceptions[0].Message);
        Assert.Equal("dispose", error.InnerExceptions[1].Message);
        Assert.Equal(1, source.Disposals);
    }

    private sealed class Rows : IEnumerable<object[]>, IEnumerator<object[]>
    {
        private bool _read;

        public int Disposals { get; private set; }
        public bool Fail { get; init; }
        public object[] Current => [this];
        object IEnumerator.Current => Current;
        public IEnumerator<object[]> GetEnumerator() => this;
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public void Reset() => throw new NotSupportedException();

        public bool MoveNext()
        {
            if (Fail)
            {
                throw new InvalidOperationException("read");
            }
            var next = !_read;
            _read = true;
            return next;
        }

        public void Dispose()
        {
            Disposals++;
            if (Fail)
            {
                throw new InvalidOperationException("dispose");
            }
        }
    }
}
