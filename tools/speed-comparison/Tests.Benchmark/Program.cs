using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Filters;
using BenchmarkSupport;
using Tests.Benchmark;

try
{
    if (args.Length > 0)
    {
        switch (args[0])
        {
            case "--startup":
                await StartupComparison.RunAsync(args);
                return 0;
            case "--round-robin":
                await RoundRobinComparison.RunAsync(args.Length > 1 ? int.Parse(args[1]) : 21);
                return 0;
            case "--analyze-regression":
                return await RegressionCommand.AnalyzeAsync(args);
            case "--append-history":
                return await RegressionCommand.AppendAsync(args);
            default:
                break;
        }
    }
}
catch (Exception ex) when (ex is ArgumentException or InvalidDataException or IOException or UnauthorizedAccessException or FormatException or OverflowException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

var config = DefaultConfig.Instance.AddFilter(new SimpleFilter(benchmark =>
    RuntimeBenchmarks.IncludeAot || !benchmark.Descriptor.Categories.Contains("AOT")));
return BenchmarkCommand.Run(args, config);
