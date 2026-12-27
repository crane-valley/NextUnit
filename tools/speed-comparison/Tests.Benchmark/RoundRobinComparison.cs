using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BenchmarkSupport;
using SpeedComparison.Analysis;

namespace Tests.Benchmark;

internal static class RoundRobinComparison
{
    internal const int ExpectedTestCount = 127;
    private const string UnknownGitValue = "unknown";

    public static async Task RunAsync(int rounds)
    {
        var repositoryRoot = FindRepositoryRoot();
        var unifiedProject = Path.Join(repositoryRoot, "tools", "speed-comparison", "UnifiedTests", "UnifiedTests.csproj");
        var frameworks = LoadFrameworks(repositoryRoot, unifiedProject);
        if (rounds <= 0 || rounds % frameworks.Count != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(rounds),
                $"Rounds must be a positive multiple of {frameworks.Count} so every participant occupies every run position equally.");
        }

        foreach (var framework in frameworks)
        {
            await BuildAsync(repositoryRoot, unifiedProject, framework);
        }

        foreach (var framework in frameworks)
        {
            await RunTestProcessAsync(framework.ExecutablePath);
        }

        var measurements = new List<Measurement>(rounds * frameworks.Count);
        for (var round = 0; round < rounds; round++)
        {
            for (var position = 0; position < frameworks.Count; position++)
            {
                var framework = frameworks[(round + position) % frameworks.Count];
                var stopwatch = Stopwatch.StartNew();
                await RunTestProcessAsync(framework.ExecutablePath);
                stopwatch.Stop();
                measurements.Add(new Measurement(round + 1, position + 1, framework.Name, stopwatch.Elapsed.TotalMilliseconds));
            }
        }

        var summaries = frameworks
            .Select(framework => Summarize(framework, measurements))
            .ToList();
        var nextUnitMedian = summaries.Single(summary => summary.Framework == "NextUnit").MedianMilliseconds;
        summaries = summaries
            .Select(summary => summary with { RelativeToNextUnit = summary.MedianMilliseconds / nextUnitMedian })
            .OrderBy(summary => summary.MedianMilliseconds)
            .ToList();

        var generatedAtUtc = DateTimeOffset.UtcNow;
        var result = new ComparisonResult
        {
            GeneratedAtUtc = generatedAtUtc,
            BenchmarkId = ComparisonResult.RoundRobinBenchmarkId,
            MetricRevision = ComparisonResult.CurrentMetricRevision,
            RunnerImage = EnvironmentValue("ImageOS") ?? "local",
            RunnerImageVersion = EnvironmentValue("ImageVersion") ?? "local",
            OperatingSystem = RuntimeInformation.OSDescription,
            Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            Runtime = RuntimeInformation.FrameworkDescription,
            DotNetSdkVersion = await CaptureProcessOutputAsync(repositoryRoot, "dotnet", "--version"),
            Processor = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? RuntimeInformation.ProcessArchitecture.ToString(),
            ProcessorCount = Environment.ProcessorCount,
            Commit = await CurrentCommitAsync(repositoryRoot),
            Reference = EnvironmentValue("GITHUB_REF") ?? await ReadGitOutputAsync(repositoryRoot, "rev-parse", "--abbrev-ref", "HEAD"),
            // The identifier has to stay unique off CI too: a run is excluded from its own baseline by
            // identifier, so a fixed local value would make every locally recorded run exclude all the others.
            RunId = EnvironmentValue("GITHUB_RUN_ID") ?? $"local-{generatedAtUtc:yyyyMMddTHHmmssfff}",
            Trigger = EnvironmentValue("GITHUB_EVENT_NAME") ?? "local",
            Rounds = rounds,
            ExpectedTestCount = ExpectedTestCount,
            Methodology = $"Cyclic round-robin across five framework-dependent and two Native AOT executables; publish/build time excluded; one untimed warm-up per participant; stdout/stderr redirected; {TestRunSummary.TestArguments}; telemetry disabled; TUnit HTML report disabled.",
            Summaries = summaries,
            Measurements = measurements
        };

        var resultsDirectory = Path.Join(repositoryRoot, "tools", "speed-comparison", "results");
        Directory.CreateDirectory(resultsDirectory);
        var jsonPath = Path.Join(resultsDirectory, "runtime-comparison.json");
        var markdownPath = Path.Join(resultsDirectory, "RUNTIME_COMPARISON.md");
        await File.WriteAllTextAsync(jsonPath, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine);
        await File.WriteAllTextAsync(markdownPath, RenderMarkdown(result));

        Console.WriteLine(RenderMarkdown(result));
        Console.WriteLine($"Raw measurements: {jsonPath}");
    }

    private static List<Framework> LoadFrameworks(string repositoryRoot, string unifiedProject)
    {
        var projectContent = File.ReadAllText(unifiedProject);
        var nextUnitContent = File.ReadAllText(Path.Join(repositoryRoot, "Directory.Build.props"));
        var executableName = OperatingSystem.IsWindows() ? "UnifiedTests.exe" : "UnifiedTests";
        var runtimeIdentifier = GetRuntimeIdentifier();
        var nextUnitVersion = ReadProperty(nextUnitContent, "Version");
        var tUnitVersion = ReadProperty(projectContent, "TUnitVersion");

        return
        [
            CreateFramework("NEXTUNIT", "NextUnit", nextUnitVersion, executableName, repositoryRoot),
            CreateFramework("TUNIT", "TUnit", tUnitVersion, executableName, repositoryRoot),
            CreateFramework("NUNIT", "NUnit", ReadProperty(projectContent, "NUnitVersion"), executableName, repositoryRoot),
            CreateFramework("MSTEST", "MSTest", ReadProperty(projectContent, "MSTestVersion"), executableName, repositoryRoot),
            CreateFramework("XUNIT", "xUnit", ReadProperty(projectContent, "XUnitVersion"), executableName, repositoryRoot),
            CreateFramework("NEXTUNIT", "NextUnit (AOT)", nextUnitVersion, executableName, repositoryRoot, runtimeIdentifier),
            CreateFramework("TUNIT", "TUnit (AOT)", tUnitVersion, executableName, repositoryRoot, runtimeIdentifier)
        ];
    }

    private static Framework CreateFramework(
        string id,
        string name,
        string version,
        string executableName,
        string repositoryRoot,
        string? runtimeIdentifier = null)
    {
        var outputDirectory = Path.Join(
            repositoryRoot,
            "tools",
            "speed-comparison",
            "UnifiedTests",
            "bin",
            $"Release-{id}",
            "net10.0");
        var executablePath = runtimeIdentifier is null
            ? Path.Join(outputDirectory, executableName)
            : Path.Join(outputDirectory, runtimeIdentifier, "publish", executableName);
        return new Framework(id, name, version, executablePath, runtimeIdentifier);
    }

    private static string GetRuntimeIdentifier()
    {
        var os = OperatingSystem.IsWindows()
            ? "win"
            : OperatingSystem.IsLinux()
                ? "linux"
                : OperatingSystem.IsMacOS()
                    ? "osx"
                    : throw new PlatformNotSupportedException($"Native AOT is not configured for {RuntimeInformation.OSDescription}.");
        var architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.X86 when OperatingSystem.IsWindows() => "x86",
            Architecture.Arm64 => "arm64",
            Architecture.Arm when OperatingSystem.IsLinux() => "arm",
            _ => throw new PlatformNotSupportedException(
                $"Native AOT is not configured for {RuntimeInformation.ProcessArchitecture} on {RuntimeInformation.OSDescription}.")
        };
        return $"{os}-{architecture}";
    }

    private static string ReadProperty(string content, string propertyName)
    {
        var match = Regex.Match(content, $@"<{Regex.Escape(propertyName)}>([^<]+)</{Regex.Escape(propertyName)}>");
        return match.Success
            ? match.Groups[1].Value
            : throw new InvalidOperationException($"MSBuild property {propertyName} was not found.");
    }

    private static async Task BuildAsync(string repositoryRoot, string projectPath, Framework framework)
    {
        var arguments = new List<string>
        {
            framework.IsAot ? "publish" : "build",
            projectPath,
            "--configuration",
            "Release",
            $"-p:TestFramework={framework.Id}",
            "--framework",
            "net10.0",
            "--verbosity",
            "quiet"
        };
        if (framework.RuntimeIdentifier is not null)
        {
            arguments.Add("-p:Aot=true");
            arguments.Add("--runtime");
            arguments.Add(framework.RuntimeIdentifier);
        }

        var output = await RunProcessAsync(
            CreateProcessStartInfo(repositoryRoot, "dotnet", arguments.ToArray()), BenchmarkProcess.BuildTimeout);
        Console.Write(output);
    }

    private static async Task RunTestProcessAsync(string executablePath)
    {
        var startInfo = CreateProcessStartInfo(Path.GetDirectoryName(executablePath)!, executablePath);
        TestRunSummary.Configure(startInfo, isTest: true);
        TestRunSummary.Verify(await RunProcessAsync(startInfo, BenchmarkProcess.RunTimeout), ExpectedTestCount);
    }

    private static async Task<string> CaptureProcessOutputAsync(string workingDirectory, string fileName, params string[] arguments)
    {
        return (await RunProcessAsync(CreateProcessStartInfo(workingDirectory, fileName, arguments), BenchmarkProcess.RunTimeout)).Trim();
    }

    internal static async Task<bool> MatchesCurrentRunAsync(ComparisonResult result)
    {
        var runId = EnvironmentValue("GITHUB_RUN_ID");
        var matchesRun = runId is null
            ? result.RunId?.StartsWith("local-", StringComparison.Ordinal) == true
            : result.RunId == runId;
        return matchesRun && !string.IsNullOrWhiteSpace(result.Commit) && result.Commit != UnknownGitValue
            && result.Commit == await CurrentCommitAsync(FindRepositoryRoot());
    }

    private static async Task<string> CurrentCommitAsync(string repositoryRoot)
        => EnvironmentValue("GITHUB_SHA") ?? await ReadGitOutputAsync(repositoryRoot, "rev-parse", "HEAD");

    private static string? EnvironmentValue(string name)
        => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : null;

    /// <summary>
    /// Reads a value from git for local runs, where the workflow environment does not supply it. A local
    /// run still has to produce a well-formed record, so a checkout without git degrades to a placeholder
    /// rather than failing the measurement.
    /// </summary>
    private static async Task<string> ReadGitOutputAsync(string repositoryRoot, params string[] arguments)
    {
        try
        {
            return await CaptureProcessOutputAsync(repositoryRoot, "git", arguments);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return UnknownGitValue;
        }
    }

    internal static ProcessStartInfo CreateProcessStartInfo(string workingDirectory, string fileName, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    private static async Task<string> RunProcessAsync(ProcessStartInfo startInfo, TimeSpan timeout)
    {
        var (exitCode, output, error, _) = await BenchmarkProcess.RunAsync(startInfo, timeout);
        if (exitCode != 0)
        {
            throw new InvalidOperationException(
                $"Process {startInfo.FileName} exited with code {exitCode}.{Environment.NewLine}{output}{error}");
        }

        return output;
    }

    private static FrameworkSummary Summarize(Framework framework, IReadOnlyCollection<Measurement> measurements)
    {
        var values = measurements
            .Where(measurement => measurement.Framework == framework.Name)
            .Select(measurement => measurement.ElapsedMilliseconds)
            .Order()
            .ToArray();
        var mean = values.Average();
        var median = values.Length % 2 == 0
            ? (values[values.Length / 2 - 1] + values[values.Length / 2]) / 2
            : values[values.Length / 2];
        var variance = values.Sum(value => Math.Pow(value - mean, 2)) / (values.Length - 1);
        return new FrameworkSummary(
            framework.Name,
            framework.Version,
            values.Length,
            mean,
            median,
            Math.Sqrt(variance),
            values[0],
            values[^1],
            0);
    }

    private static string RenderMarkdown(ComparisonResult result)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# Round-robin runtime comparison");
        builder.AppendLine();
        builder.AppendLine($"Generated: {result.GeneratedAtUtc:yyyy-MM-dd HH:mm:ss} UTC");
        builder.AppendLine();
        builder.AppendLine($"Environment: {result.OperatingSystem} ({result.Architecture})");
        builder.AppendLine();
        builder.AppendLine($".NET SDK / Runtime: {result.DotNetSdkVersion} / {result.Runtime}");
        builder.AppendLine();
        builder.AppendLine($"Processor: {result.Processor}");
        builder.AppendLine();
        builder.AppendLine($"Workload: {result.ExpectedTestCount} tests, {result.Rounds} measured runs per participant");
        builder.AppendLine();
        builder.AppendLine("| Framework | Version | Runs | Mean | Median | StdDev | Min | Max | Median / NextUnit |");
        builder.AppendLine("| --------- | ------- | ---: | ---: | -----: | -----: | --: | --: | ----------------: |");
        foreach (var summary in result.Summaries)
        {
            builder.AppendLine(
                $"| {summary.Framework} | {summary.Version} | {summary.Runs} | {summary.MeanMilliseconds:F2}ms | {summary.MedianMilliseconds:F2}ms | {summary.StandardDeviationMilliseconds:F2}ms | {summary.MinimumMilliseconds:F2}ms | {summary.MaximumMilliseconds:F2}ms | {summary.RelativeToNextUnit:F2}x |");
        }

        builder.AppendLine();
        builder.AppendLine("Method:");
        builder.AppendLine();
        builder.AppendLine("- Cyclic round-robin across five framework-dependent and two Native AOT executables, with one untimed warm-up per participant.");
        builder.AppendLine("- Runtime samples exclude build and Native AOT publish time; both AOT executables target the host RID.");
        builder.AppendLine("- Standalone MTP executables with stdout and stderr redirected.");
        builder.AppendLine($"- Common `{TestRunSummary.TestArguments}` arguments and telemetry disabled.");
        builder.AppendLine("- TUnit HTML report generation disabled.");
        return builder.ToString();
    }

    internal static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(Environment.CurrentDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Join(directory.FullName, "NextUnit.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidDataException("Repository root was not found. Run inside the checkout or specify --result, --report and --record for analysis.");
    }

    private sealed record Framework(
        string Id,
        string Name,
        string Version,
        string ExecutablePath,
        string? RuntimeIdentifier)
    {
        public bool IsAot => RuntimeIdentifier is not null;
    }
}
