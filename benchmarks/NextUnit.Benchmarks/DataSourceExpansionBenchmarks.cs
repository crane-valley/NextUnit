using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using NextUnit.Internal;

namespace NextUnit.Benchmarks;

[SimpleJob(RunStrategy.Monitoring, iterationCount: 10)]
[MemoryDiagnoser]
public class DataSourceExpansionBenchmarks
{
    private object[][] _rows = [];
    private TestDataDescriptor _eagerDescriptor = null!;
    private TestDataDescriptor _deferredDescriptor = null!;
    private TestDataDescriptor _deferredAsyncDescriptor = null!;

    [Params(100, 1_000, 10_000)]
    public int RowCount { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _rows = Enumerable.Range(0, RowCount)
            .Select(static index => new object[] { index, index, index * 2 })
            .ToArray();

        _eagerDescriptor = CreateDescriptor(deferred: false);
        _deferredDescriptor = CreateDescriptor(deferred: true);
        _deferredAsyncDescriptor = CreateAsyncDescriptor();
    }

    [Benchmark(Description = "Discovery: eager expansion of every row", Baseline = true)]
    public async Task<int> EagerDiscoveryAsync()
    {
        var testCases = await TestDataExpander.ExpandAsync([_eagerDescriptor], CancellationToken.None);
        return testCases.Count;
    }

    [Benchmark(Description = "Discovery: deferred placeholder only")]
    public async Task<int> DeferredDiscoveryAsync()
    {
        var testCases = await TestDataExpander.ExpandAsync([_deferredDescriptor], CancellationToken.None);
        return testCases.Count;
    }

    [Benchmark(Description = "Execution: deferred fan-out into rows")]
    public async Task<int> DeferredExecutionFanOutAsync()
    {
        var testCases = await TestDataExpander.ExpandDeferredAsync(_deferredDescriptor, CancellationToken.None);
        return testCases.Count;
    }

    [Benchmark(Description = "Execution: deferred async fan-out into rows")]
    public async Task<int> DeferredAsyncExecutionFanOutAsync()
    {
        var testCases = await TestDataExpander.ExpandDeferredAsync(_deferredAsyncDescriptor, CancellationToken.None);
        return testCases.Count;
    }

    private TestDataDescriptor CreateAsyncDescriptor()
    {
        var rows = _rows;

        return new TestDataDescriptor
        {
            BaseId = "NextUnit.Benchmarks.DataSourceExpansionBenchmarks.AddAsync",
            DisplayName = "AddAsync",
            TestClass = typeof(BenchmarkDataTarget),
            MethodName = nameof(BenchmarkDataTarget.Add),
            DataSourceName = "StreamedRows",
            DataSourceType = typeof(DataSourceExpansionBenchmarks),
            ParameterTypes = [typeof(int), typeof(int), typeof(int)],
            DeferredEnumeration = true,
            TestClassFactory = static (_, _) => new BenchmarkDataTarget(),
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask,
            AsyncDataSourceProvider = ct => StreamRowsAsync(rows, ct)
        };
    }

    private static async IAsyncEnumerable<object?> StreamRowsAsync(
        object[][] rows,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.CompletedTask;

        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return row;
        }
    }

    private TestDataDescriptor CreateDescriptor(bool deferred)
    {
        var rows = _rows;

        return new TestDataDescriptor
        {
            BaseId = "NextUnit.Benchmarks.DataSourceExpansionBenchmarks.Add",
            DisplayName = "Add",
            TestClass = typeof(BenchmarkDataTarget),
            MethodName = nameof(BenchmarkDataTarget.Add),
            DataSourceName = "Rows",
            DataSourceType = typeof(DataSourceExpansionBenchmarks),
            ParameterTypes = [typeof(int), typeof(int), typeof(int)],
            DeferredEnumeration = deferred,
            TestClassFactory = static (_, _) => new BenchmarkDataTarget(),
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask,
            DataSourceProvider = () => rows
        };
    }

    private sealed class BenchmarkDataTarget
    {
        public void Add(int a, int b, int expected)
        {
        }
    }
}
