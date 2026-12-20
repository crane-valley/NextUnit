using System.Runtime.InteropServices;
using BenchmarkDotNet.Attributes;

namespace Tests.Benchmark;

[Config(typeof(BenchmarkConfig))]
public class BenchmarkBase
{
    protected readonly Stream OutputStream = Console.OpenStandardOutput();

    protected static readonly string UnifiedPath = Path.Combine(RoundRobinComparison.FindRepositoryRoot(), "tools", "speed-comparison", "UnifiedTests");

    protected static readonly string Framework = GetFramework();

    private static string GetFramework()
    {
        return $"net{Environment.Version.Major}.{Environment.Version.Minor}";
    }

    [GlobalCleanup]
    public async Task FlushStreamAsync()
    {
        await OutputStream.FlushAsync();
    }

    protected string GetExecutableFileName()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return "UnifiedTests.exe";
        }

        return "UnifiedTests";
    }
}
