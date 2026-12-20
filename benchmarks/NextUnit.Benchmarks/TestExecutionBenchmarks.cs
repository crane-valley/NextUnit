using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using NextUnit.Core;
using NextUnit.Internal;

namespace NextUnit.Benchmarks;

[SimpleJob(RunStrategy.Monitoring, iterationCount: 10)]
[MemoryDiagnoser]
public class TestExecutionBenchmarks
{
    private readonly CountingSink _sink = new();
    private TestCaseDescriptor[] _tests = [];

    [Params(100, 1_000, 10_000)]
    public int TestCount { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _tests = Enumerable.Range(0, TestCount)
            .Select(static index => new TestCaseDescriptor
            {
                Id = new TestCaseId($"BenchmarkTests.Test{index}"),
                DisplayName = $"Test{index}",
                TestClass = typeof(BenchmarkTestClass),
                MethodName = nameof(BenchmarkTestClass.Run),
                TestClassFactory = static (_, _) => new BenchmarkTestClass(),
                TestMethod = static (instance, cancellationToken) =>
                    ((BenchmarkTestClass)instance).Run(cancellationToken)
            })
            .ToArray();
    }

    [Benchmark(Description = "Execute tests through the NextUnit engine")]
    public async Task ExecuteTestsAsync()
    {
        _sink.Passed = 0;
        _sink.Unexpected = 0;
        await new TestExecutionEngine().RunAsync(_tests, _sink, CancellationToken.None);
        if (_sink.Passed != TestCount || _sink.Unexpected != 0)
        {
            throw new InvalidOperationException($"Expected {TestCount} passes, got {_sink.Passed} passes and {_sink.Unexpected} other outcomes.");
        }
    }

    private sealed class BenchmarkTestClass
    {
        public Task Run(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class CountingSink : ITestExecutionSink
    {
        public int Passed;
        public int Unexpected;

        private static Task Count(ref int counter)
        {
            Interlocked.Increment(ref counter);
            return Task.CompletedTask;
        }

        public Task ReportPassedAsync(
            TestCaseDescriptor test,
            string? output = null,
            IReadOnlyList<Artifact>? artifacts = null) =>
            Count(ref Passed);

        public Task ReportFailedAsync(
            TestCaseDescriptor test,
            AssertionFailedException ex,
            string? output = null,
            IReadOnlyList<Artifact>? artifacts = null) =>
            Count(ref Unexpected);

        public Task ReportErrorAsync(
            TestCaseDescriptor test,
            Exception ex,
            string? output = null,
            IReadOnlyList<Artifact>? artifacts = null) =>
            Count(ref Unexpected);

        public Task ReportSkippedAsync(
            TestCaseDescriptor test,
            IReadOnlyList<Artifact>? artifacts = null) =>
            Count(ref Unexpected);
    }
}
