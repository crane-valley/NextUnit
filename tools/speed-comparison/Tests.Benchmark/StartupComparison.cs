using System.Globalization;
using System.Text.Json;
using BenchmarkSupport;
using SpeedComparison.Analysis;

namespace Tests.Benchmark;

internal static class StartupComparison
{
    private const string SingleUid = "UnifiedTests.ScaleTests.SmallTest_001";
    private const string EditedUid = "UnifiedTests.EditProbe.Recompiled";
    private const string RevisionVariable = "BENCHMARK_EDIT_REVISION";

    public static async Task RunAsync(string[] args)
    {
        if (args.Length != 2 ||
            !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var rounds) ||
            rounds is < 1 or > 100)
        {
            throw new ArgumentException("Expected --startup <rounds> with 1 to 100 measured rounds.");
        }

        var root = RoundRobinComparison.FindRepositoryRoot();
        var benchmark = Path.Join(root, "tools", "speed-comparison");
        var source = Path.Join(benchmark, "UnifiedTests");
        // Preserve the project's relative references to src. Only edit our private copy.
        var scratch = Path.Join(root, "artifacts", $"startup-{Guid.NewGuid():N}");
        var directory = Path.Join(scratch, "UnifiedTests");
        var probe = Path.Join(directory, "EditProbe.cs");
        var executable = Path.Join(directory, "bin", "Release-NEXTUNIT", "net10.0",
            OperatingSystem.IsWindows() ? "UnifiedTests.exe" : "UnifiedTests");
        var samples = new Dictionary<string, List<double>>();
        Directory.CreateDirectory(directory);
        try
        {
            foreach (var props in new[] { "Directory.Build.props", "Directory.Packages.props" })
            {
                File.Copy(Path.Join(benchmark, props), Path.Join(scratch, props));
            }
            File.Copy(Path.Join(source, "UnifiedTests.csproj"), Path.Join(directory, "UnifiedTests.csproj"));
            WriteProbe(0);
            await BuildAsync(restore: true);
            for (var round = 0; round <= rounds; round++)
            {
                Record(round, "One-test project", await RunTestsAsync(1, revision: 0));
            }

            File.Delete(probe);
            foreach (var file in Directory.EnumerateFiles(source, "*.cs"))
            {
                File.Copy(file, Path.Join(directory, Path.GetFileName(file)));
            }
            await BuildAsync();
            const int count = RoundRobinComparison.ExpectedTestCount;
            for (var round = 0; round <= rounds; round++)
            {
                var help = await RunProcessAsync(["--help"], isTest: false);
                if (!help.Output.Contains("--nextunit-replay", StringComparison.Ordinal))
                {
                    throw new InvalidDataException("Expected the NextUnit test host.");
                }
                Record(round, "Host help", help.Ms);

                var listing = await RunProcessAsync(["--list-tests", "json"], isTest: false);
                using var json = JsonDocument.Parse(listing.Output);
                var ids = json.RootElement.GetProperty("tests").EnumerateArray()
                    .Select(test => test.GetProperty("uid").GetString()).ToArray();
                if (ids.Length != count || ids.Distinct(StringComparer.Ordinal).Count() != count ||
                    ids.Any(string.IsNullOrEmpty) || !ids.Contains(SingleUid, StringComparer.Ordinal))
                {
                    throw new InvalidDataException($"Expected {count} distinct UIDs including {SingleUid}.");
                }
                Record(round, $"Discover {count} and print JSON", listing.Ms);
                Record(round, $"Run one of {count}", await RunTestsAsync(1, SingleUid));
                Record(round, $"Run all {count}", await RunTestsAsync(count));
            }

            for (var round = 0; round <= rounds; round++)
            {
                WriteProbe(round);
                var build = await BuildAsync();
                if (round == 0)
                {
                    await RunTestsAsync(count + 1, revision: round);
                }
                var rerun = await RunTestsAsync(1, EditedUid, round);
                Record(round, "Edit / incremental build", build);
                Record(round, "Edit / rerun changed test", rerun);
                Record(round, "Edit / build + rerun", build + rerun);
            }
        }
        finally
        {
            try
            {
                Directory.Delete(scratch, recursive: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // A lingering file lock must not replace a benchmark failure or discard valid samples.
                Console.Error.WriteLine($"Warning: could not remove '{scratch}' ({error.GetType().Name}).");
            }
        }

        Console.WriteLine("### NextUnit short runs (JIT)");
        Console.WriteLine();
        Console.WriteLine("| Operation | Median (ms) | Samples (ms) |");
        Console.WriteLine("| --- | ---: | --- |");
        foreach (var (name, values) in samples)
        {
            var raw = string.Join(", ", values.Select(value => value.ToString("F2", CultureInfo.InvariantCulture)));
            Console.WriteLine(FormattableString.Invariant($"| {name} | {RobustStatistics.Median(values):F2} | {raw} |"));
        }
        Console.WriteLine();
        Console.WriteLine("Each command starts a new process. Help, discovery and execution overlap. One warm-up per command is excluded.");

        void Record(int round, string name, double ms)
        {
            if (round == 0)
            {
                samples.Add(name, []);
                return;
            }
            samples[name].Add(ms);
        }

        void WriteProbe(int revision) => File.WriteAllText(probe, $$"""
            namespace UnifiedTests;

            public class EditProbe
            {
                [NextUnit.Test]
                public void Recompiled() =>
                    NextUnit.Assert.Equal("{{revision.ToString(CultureInfo.InvariantCulture)}}", System.Environment.GetEnvironmentVariable("{{RevisionVariable}}"));
            }
            """);

        async Task<double> BuildAsync(bool restore = false)
        {
            var start = RoundRobinComparison.CreateProcessStartInfo(directory, "dotnet", "build", "UnifiedTests.csproj",
                "-c", "Release", "-p:TestFramework=NEXTUNIT", "--verbosity", "quiet");
            if (!restore)
            {
                start.ArgumentList.Add("--no-restore");
            }
            TestRunSummary.Configure(start, isTest: false);
            var (status, output, error, time) = await BenchmarkProcess.RunAsync(start, BenchmarkProcess.BuildTimeout);
            if (status != 0)
            {
                throw new InvalidDataException($"Startup benchmark build failed ({status}).{Environment.NewLine}{output}{error}");
            }
            return time.TotalMilliseconds;
        }

        async Task<double> RunTestsAsync(int expected, string? uid = null, int? revision = null)
        {
            var run = await RunProcessAsync(uid is null ? [] : ["--filter-uid", uid], isTest: true, revision);
            TestRunSummary.Verify(run.Output, expected);
            return run.Ms;
        }

        async Task<(string Output, double Ms)> RunProcessAsync(string[] options, bool isTest, int? revision = null)
        {
            var start = RoundRobinComparison.CreateProcessStartInfo(Path.GetDirectoryName(executable)!, executable, options);
            TestRunSummary.Configure(start, isTest);
            start.Environment[RevisionVariable] = revision?.ToString(CultureInfo.InvariantCulture);
            var (status, output, error, time) = await BenchmarkProcess.RunAsync(start, BenchmarkProcess.RunTimeout);
            if (status != 0)
            {
                throw new InvalidDataException($"Startup benchmark failed ({status}).{Environment.NewLine}{output}{error}");
            }
            return (output, time.TotalMilliseconds);
        }
    }
}
