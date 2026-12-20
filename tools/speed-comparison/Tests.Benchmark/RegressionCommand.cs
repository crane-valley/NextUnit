using System.Text.Json;
using SpeedComparison.Analysis;

namespace Tests.Benchmark;

/// <summary>The command-line surface of the performance regression gate.</summary>
internal static class RegressionCommand
{
    private const string HistoryOption = "--history";
    private const string ResultOption = "--result";
    private const string RecordOption = "--record";
    private const string ReportOption = "--report";
    private const string SeriesOption = "--series";

    /// <summary>
    /// Compares the run in the result file against the rolling history and writes the report, the verdict,
    /// and the record the history would receive. Invalid input and confirmed regressions fail the command.
    /// </summary>
    public static async Task<int> AnalyzeAsync(string[] args)
    {
        var options = ParseOptions(args, HistoryOption, RecordOption, ResultOption, ReportOption, SeriesOption);
        var repositoryRoot = RoundRobinComparison.FindRepositoryRoot();
        var resultsDirectory = Path.Join(repositoryRoot, "tools", "speed-comparison", "results");
        var resultPath = options.GetValueOrDefault(ResultOption) ?? Path.Join(resultsDirectory, "runtime-comparison.json");
        var historyPath = options.GetValueOrDefault(HistoryOption);
        var recordPath = options.GetValueOrDefault(RecordOption) ?? Path.Join(resultsDirectory, "history-record.json");
        var reportPath = options.GetValueOrDefault(ReportOption) ?? Path.Join(resultsDirectory, "REGRESSION_REPORT.md");
        var series = ParseSeries(options.GetValueOrDefault(SeriesOption));

        if (!File.Exists(resultPath))
        {
            Console.Error.WriteLine($"Comparison result {resultPath} was not found; run --round-robin first.");
            return 1;
        }

        ComparisonResult result;
        try
        {
            result = JsonSerializer.Deserialize<ComparisonResult>(await File.ReadAllTextAsync(resultPath))
                ?? throw new InvalidDataException($"{resultPath} deserialised to null.");
        }
        catch (JsonException exception)
        {
            // The checked-in result predates the environment metadata the gate keys on, so a stale file
            // has to say so rather than surface as a bare deserialisation failure.
            Console.Error.WriteLine(
                $"{resultPath} is missing fields the regression gate requires. "
                + $"Re-run --round-robin to produce a current result. ({exception.Message})");
            return 1;
        }

        if (historyPath is not null && !File.Exists(historyPath))
        {
            Console.Error.WriteLine($"History file {historyPath} was not found. Omit --history to start with an empty baseline.");
            return 1;
        }

        var skippedRecords = 0;
        IReadOnlyList<HistoryRecord> history = historyPath is null
            ? []
            : PerformanceHistoryStore.Read(historyPath, out skippedRecords);

        var gate = RegressionGate.Evaluate(result, history, series, skippedRecords);
        var report = RegressionReport.Render(gate);

        EnsureDirectory(reportPath);
        await File.WriteAllTextAsync(reportPath, report);
        EnsureDirectory(recordPath);
        await File.WriteAllTextAsync(recordPath, PerformanceHistoryStore.Serialize(gate.Record) + Environment.NewLine);

        Console.WriteLine(report);
        Console.WriteLine($"Regression report: {reportPath}");
        Console.WriteLine($"History record: {recordPath}");

        if (!gate.HasConfirmedRegression)
        {
            return 0;
        }

        Console.Error.WriteLine(
            "A performance regression was confirmed by two consecutive recorded runs. "
            + "See the regression report for the participants and thresholds involved.");
        return 1;
    }

    /// <summary>Appends a record produced by <see cref="AnalyzeAsync"/> to the rolling history file.</summary>
    public static async Task<int> AppendAsync(string[] args)
    {
        var options = ParseOptions(args, HistoryOption, RecordOption);
        var historyPath = options.GetValueOrDefault(HistoryOption);
        var recordPath = options.GetValueOrDefault(RecordOption);
        if (historyPath is null || recordPath is null)
        {
            Console.Error.WriteLine($"--append-history requires {HistoryOption} and {RecordOption}.");
            return 1;
        }

        if (!File.Exists(recordPath))
        {
            Console.Error.WriteLine($"History record {recordPath} was not found.");
            return 1;
        }

        var record = PerformanceHistoryStore.Deserialize(await File.ReadAllTextAsync(recordPath));
        PerformanceHistoryStore.Append(historyPath, record);
        Console.WriteLine(
            $"Appended run {record.RunId} ({record.Commit}) to {historyPath}, "
            + $"keeping at most {PerformanceHistoryStore.MaximumRecords} runs.");
        return 0;
    }

    private static GateSeries ParseSeries(string? value) => value switch
    {
        null or "baseline" => GateSeries.Baseline,
        "pull-request" => GateSeries.PullRequest,
        _ => throw new ArgumentException($"Unknown series '{value}'; expected 'baseline' or 'pull-request'.", nameof(value))
    };

    private static void EnsureDirectory(string filePath)
    {
        if (Path.GetDirectoryName(filePath) is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
        }
    }

    private static Dictionary<string, string> ParseOptions(string[] args, params string[] allowed)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 1; i < args.Length; i += 2)
        {
            var option = args[i];
            if (!allowed.Contains(option, StringComparer.Ordinal))
            {
                throw new ArgumentException($"Unknown option {option}.");
            }

            if (i + 1 == args.Length || string.IsNullOrWhiteSpace(args[i + 1])
                || args[i + 1].StartsWith("--", StringComparison.Ordinal)
                || !options.TryAdd(option, args[i + 1]))
            {
                throw new ArgumentException($"Expected exactly one value for {option}.");
            }
        }

        return options;
    }
}
