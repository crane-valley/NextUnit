using BenchmarkDotNet.Attributes;
using NextUnit.Internal;

namespace NextUnit.Benchmarks;

[MemoryDiagnoser]
public class ParallelSchedulerBenchmarks
{
    private List<TestCaseDescriptor> _tests = null!;
    private DependencyGraph _graph = null!;

    [Params(100, 1_000, 10_000)]
    public int TestCount { get; set; }

    public enum Workload
    {
        Independent,
        DependencyChain,
        DistinctKeys,
        LinkedKeys
    }

    [ParamsAllValues]
    public Workload Scenario { get; set; }

    [GlobalSetup(Target = nameof(PlanAndBatchAsync))]
    public void Setup()
    {
        _tests = Enumerable.Range(0, TestCount)
            .Select(index => new TestCaseDescriptor
            {
                Id = new TestCaseId($"SchedulerTests.Test{index}"),
                DisplayName = $"Test{index}",
                Dependencies = Scenario == Workload.DependencyChain && index > 0
                    ? [new TestCaseId($"SchedulerTests.Test{index - 1}")]
                    : [],
                Parallel = Scenario switch
                {
                    Workload.DistinctKeys => new ParallelInfo { NotInParallel = true, ConstraintKeys = [$"key{index}"] },
                    Workload.LinkedKeys => new ParallelInfo { NotInParallel = true, ConstraintKeys = [$"key{index}", $"key{index + 1}"] },
                    _ => new ParallelInfo { ParallelLimit = 8 }
                }
            })
            .ToList();
    }

    [GlobalSetup(Target = nameof(CreateExecutionBatchesAsync))]
    public void SetupGraph()
    {
        Setup();
        _graph = DependencyGraph.Build(_tests);
    }

    [Benchmark]
    public async Task<int> PlanAndBatchAsync()
    {
        var plan = ParallelScheduler.Plan(_tests, null, CancellationToken.None);
        var cases = 0;
        await foreach (var batch in plan.Batches)
        {
            cases += batch.Tests.Count;
        }
        return cases == TestCount ? cases : throw new InvalidOperationException("Incomplete schedule.");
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
