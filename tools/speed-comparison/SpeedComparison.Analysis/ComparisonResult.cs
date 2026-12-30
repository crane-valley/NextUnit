namespace SpeedComparison.Analysis;

public sealed record Measurement(int Round, int Position, string Framework, double ElapsedMilliseconds);

public sealed record FrameworkSummary(
    string Framework,
    string Version,
    int Runs,
    double MeanMilliseconds,
    double MedianMilliseconds,
    double StandardDeviationMilliseconds,
    double MinimumMilliseconds,
    double MaximumMilliseconds,
    double RelativeToNextUnit);

public sealed record ComparisonResult
{
    public const string RoundRobinBenchmarkId = "round-robin-runtime";

    // Bump this when runs stop being comparable for a reason that no count shows, such as the warm-up,
    // the process arguments, the normalization or which tests make up the suite.
    public const int CurrentMetricRevision = 4;

    public required DateTimeOffset GeneratedAtUtc { get; init; }

    public required string BenchmarkId { get; init; }

    public required int MetricRevision { get; init; }

    public required string RunnerImage { get; init; }

    public required string RunnerImageVersion { get; init; }

    public required string OperatingSystem { get; init; }

    public required string Architecture { get; init; }

    public required string Runtime { get; init; }

    public required string DotNetSdkVersion { get; init; }

    public required string Processor { get; init; }

    public required int ProcessorCount { get; init; }

    public required string Commit { get; init; }

    public required string Reference { get; init; }

    public required string RunId { get; init; }

    public required string Trigger { get; init; }

    public required int Rounds { get; init; }

    public required int ExpectedTestCount { get; init; }

    public required string Methodology { get; init; }

    public required IReadOnlyList<FrameworkSummary> Summaries { get; init; }

    public required IReadOnlyList<Measurement> Measurements { get; init; }
}
