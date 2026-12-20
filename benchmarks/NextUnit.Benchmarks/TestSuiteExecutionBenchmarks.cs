using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using BenchmarkSupport;

namespace NextUnit.Benchmarks;

/// <summary>
/// Benchmarks comparing NextUnit performance with baseline measurements
/// </summary>
[MemoryDiagnoser]
[SimpleJob(warmupCount: 3, iterationCount: 10)]
public class TestSuiteExecutionBenchmarks
{
    private static readonly string _repositoryRoot = GetRepositoryRoot();
    private static readonly string _sampleTestsPath = Path.Combine(_repositoryRoot, "samples", "NextUnit.SampleTests", "NextUnit.SampleTests.csproj");

    [GlobalSetup]
    public Task BuildSampleSuiteAsync() =>
        RunProcessAsync("dotnet", ["build", _sampleTestsPath, "--configuration", "Release"], verifySuite: false);

    /// <summary>
    /// Locates the repository root by walking up from the assembly location.
    /// This approach works regardless of where BenchmarkDotNet places its output artifacts.
    /// </summary>
    private static string GetRepositoryRoot()
    {
        // Start from the benchmark assembly location and walk up to find the repository root
        var assemblyLocation = AppContext.BaseDirectory;
        var directory = new DirectoryInfo(assemblyLocation);

        while (directory != null)
        {
            // Look for a marker file that exists in the repository root (e.g., .git directory or a specific file)
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")) ||
                File.Exists(Path.Combine(directory.FullName, "NextUnit.slnx")))
            {
                return directory.FullName;
            }
            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root. Ensure the benchmark is run from within the NextUnit repository.");
    }

    [Benchmark(Description = "NextUnit sample suite process execution")]
    public Task NextUnitSampleTestsAsync() =>
        RunProcessAsync(SampleExecutable(false), ["--no-ansi", "--no-progress"]);

    private static string SampleExecutable(bool nativeAot)
    {
        var directory = nativeAot
            ? Path.Join(_repositoryRoot, "aot-publish")
            : Path.Join(Path.GetDirectoryName(_sampleTestsPath), "bin", "Release", "net10.0");
        return Path.Join(directory, OperatingSystem.IsWindows() ? "NextUnit.SampleTests.exe" : "NextUnit.SampleTests");
    }

    internal static async Task RunNightlyAsync(string[] args)
    {
        if (args is not [_, "jit" or "aot" or "performance"] and not [_, "memory", _])
        {
            throw new ArgumentException("Expected jit, aot, performance or memory <report path>.");
        }

        var executable = SampleExecutable(args[1] == "aot");
        if (args is [_, "memory", var report])
        {
            await RunProcessAsync("/usr/bin/time", ["-v", "-o", report, executable, "--no-ansi", "--no-progress"], logSummary: true);
            var lines = await File.ReadAllLinesAsync(report);
            var peak = lines.Single(line => line.Contains("Maximum resident set size (kbytes):", StringComparison.Ordinal));
            if (!long.TryParse(peak.Split(':')[1], out var kb) || kb <= 0)
            {
                throw new InvalidDataException("Missing peak memory measurement.");
            }
            Console.WriteLine(peak.Trim());
            return;
        }

        var runs = args[1] == "performance" ? 5 : 1;
        double totalMs = 0;
        for (var i = 1; i <= runs; i++)
        {
            var elapsed = await RunProcessAsync(executable, ["--no-ansi", "--no-progress"], logSummary: true);
            totalMs += elapsed.TotalMilliseconds;
            Console.WriteLine($"Run {i}/{runs} took {elapsed.TotalMilliseconds:F1} ms.");
        }

        Console.WriteLine($"Mean sample process wall time including startup: {totalMs / runs:F1} ms.");
    }

    private static async Task<TimeSpan> RunProcessAsync(string executable, string[] arguments, bool verifySuite = true, bool logSummary = false)
    {
        var psi = new ProcessStartInfo
        {
            FileName = executable,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }

        TestRunSummary.Configure(psi);
        psi.Environment["LC_ALL"] = "C";
        var start = Stopwatch.GetTimestamp();
        using var process = Process.Start(psi);
        if (process == null)
        {
            throw new InvalidOperationException("Failed to start process");
        }

        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        var elapsed = Stopwatch.GetElapsedTime(start);
        var output = await outputTask;
        var error = await errorTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Process failed: {output}{error}");
        }

        if (verifySuite)
        {
            var skipped = 10 + (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() ? 1 : 0)
                + (Environment.Is64BitProcess ? 0 : 2);
            var summary = TestRunSummary.Verify(output, 410, skipped);
            if (logSummary)
            {
                Console.WriteLine(summary);
            }
        }

        return elapsed;
    }
}
