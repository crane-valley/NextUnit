using BenchmarkSupport;

if (args is ["--sample-suite", ..])
{
    await NextUnit.Benchmarks.TestSuiteExecutionBenchmarks.RunNightlyAsync(args);
    return 0;
}

return BenchmarkCommand.Run(args);
