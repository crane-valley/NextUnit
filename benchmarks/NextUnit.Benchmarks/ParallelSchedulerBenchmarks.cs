using BenchmarkDotNet.Attributes;
using NextUnit.Internal;

namespace NextUnit.Benchmarks;

[MemoryDiagnoser]
public class ParallelSchedulerBenchmarks
{
    private DependencyGraph _graph = null!;

    [Params(100, 1_000, 10_000)]
    public int TestCount { get; set; }

    public enum Workload
    {
        Independent,
        DependencyChain,
        DistinctKeys
    }

    [ParamsAllValues]
    public Workload Scenario { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var tests = Enumerable.Range(0, TestCount)
            .Select(index => new TestCaseDescriptor
            {
                Id = new TestCaseId($"SchedulerTests.Test{index}"),
                DisplayName = $"Test{index}",
                Dependencies = Scenario == Workload.DependencyChain && index > 0
                    ? [new TestCaseId($"SchedulerTests.Test{index - 1}")]
                    : [],
                Parallel = Scenario == Workload.DistinctKeys
                    ? new ParallelInfo { NotInParallel = true, ConstraintKeys = [$"key{index}"] }
                    : new ParallelInfo { ParallelLimit = 8 }
            })
            .ToArray();

        _graph = DependencyGraph.Build(tests);
    }

    [Benchmark]
    public async Task<int> CreateExecutionBatchesAsync()
    {
        var batchCount = 0;
        var scheduler = new ParallelScheduler(_graph);
        await foreach (var _ in scheduler.GetExecutionBatchesAsync(CancellationToken.None))
        {
            batchCount++;
        }

        return batchCount;
    }
}
