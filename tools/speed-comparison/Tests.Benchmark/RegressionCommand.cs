using System.Text.Json;
using System.Text.Json.Serialization;
using SpeedComparison.Analysis;

namespace Tests.Benchmark;

/// <summary>The command-line surface of the performance regression gate.</summary>
internal static class RegressionCommand
{
    private const string HistoryOption = "--history";
    private const string ResultOption = "--result";
    private const string RecordOption = "--record";
    private const string ReportOption = "--report";
    private const string AssessmentOption = "--assessment";
    private const string SeriesOption = "--series";

    /// <summary>
    /// Compares the run in the result file against the rolling history and writes the report, the verdict,
    /// and the record the history would receive. Invalid input and confirmed regressions fail the command.
    /// </summary>
    public static async Task<int> AnalyzeAsync(string[] args)
    {
        var options = ParseOptions(args, HistoryOption, RecordOption, ResultOption, ReportOption, AssessmentOption, SeriesOption);
        string? resultsDirectory = null;
        string Resolve(string option, string name)
        {
            if (options.TryGetValue(option, out var value))
            {
                return value;
            }

            resultsDirectory ??= Path.Join(RoundRobinComparison.FindRepositoryRoot(), "tools", "speed-comparison", "results");
            return Path.Join(resultsDirectory, name);
        }

        var resultPath = Resolve(ResultOption, "runtime-comparison.json");
        var historyPath = options.GetValueOrDefault(HistoryOption);
        var recordPath = Resolve(RecordOption, "history-record.json");
        var reportPath = Resolve(ReportOption, "REGRESSION_REPORT.md");
        var assessmentPath = options.GetValueOrDefault(AssessmentOption);
        RequireDistinctPaths(resultPath, historyPath, recordPath, reportPath, assessmentPath);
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
            // Older snapshots can predate the environment metadata required by the gate.
            Console.Error.WriteLine(
                $"{resultPath} is missing fields the regression gate requires. "
                + $"Re-run --round-robin to produce a current result. ({exception.Message})");
            return 1;
        }

        if (!options.ContainsKey(ResultOption) && !await RoundRobinComparison.MatchesCurrentRunAsync(result))
        {
            Console.Error.WriteLine(
                $"The default measurement in {resultPath} does not match the current run or the commit could not be verified. "
                + "Run --round-robin first or pass --result explicitly to analyze a saved measurement.");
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

        await WriteOutputAsync(reportPath, report);
        await WriteOutputAsync(recordPath, PerformanceHistoryStore.Serialize(gate.Record) + Environment.NewLine);

        if (assessmentPath is not null)
        {
            // Keep the presentation data separate from the history schema and the human-readable report.
            var assessment = new
            {
                result.RunId,
                result.Commit,
                result.GeneratedAtUtc,
                Series = gate.Series.ToString(),
                gate.BaselineRunCount,
                gate.SkippedRecordCount,
                gate.ReferenceVersionChanges,
                gate.Assessments,
                gate.CrossModeAssessments,
                RegressionGate.MinimumBaselineRuns,
                RegressionGate.MinimumComparableSamples,
                RegressionGate.MinimumRelativeChange,
                RegressionGate.RobustDeviationMultiple,
                RegressionGate.SignificanceLevel
            };
            var settings = new JsonSerializerOptions
            {
                // A non-finite ratio must not replace the gate's exit code with a serialization error.
                NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
                Converters = { new JsonStringEnumConverter<RegressionVerdict>() }
            };
            await WriteOutputAsync(assessmentPath, JsonSerializer.Serialize(assessment, settings) + Environment.NewLine);
        }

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

        RequireDistinctPaths(historyPath, recordPath);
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

    private static void RequireDistinctPaths(params string?[] paths)
    {
        var comparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var seen = new HashSet<string>(comparer);
        foreach (var path in paths)
        {
            if (path is null)
            {
                continue;
            }

            var fullPath = Path.GetFullPath(path);
            var resolved = Path.GetPathRoot(fullPath)!;
            foreach (var part in fullPath[resolved.Length..].Split(Path.DirectorySeparatorChar))
            {
                resolved = Path.Join(resolved, part);
                if (Directory.Exists(resolved))
                {
                    resolved = Directory.ResolveLinkTarget(resolved, returnFinalTarget: true)?.FullName ?? resolved;
                }
                else if (File.Exists(resolved))
                {
                    resolved = File.ResolveLinkTarget(resolved, returnFinalTarget: true)?.FullName ?? resolved;
                }
            }

            if (!seen.Add(resolved))
            {
                throw new ArgumentException($"Inputs and outputs must use distinct paths. Repeated path: {path}");
            }
        }
    }

    private static GateSeries ParseSeries(string? value) => value switch
    {
        null or "baseline" => GateSeries.Baseline,
        "pull-request" => GateSeries.PullRequest,
        _ => throw new ArgumentException($"Unknown series '{value}'; expected 'baseline' or 'pull-request'.", nameof(value))
    };

    private static async Task WriteOutputAsync(string path, string contents)
    {
        // Replace the directory entry so an existing hard link cannot truncate an input file.
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, Path.GetRandomFileName());
        try
        {
            await File.WriteAllTextAsync(temporary, contents);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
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
