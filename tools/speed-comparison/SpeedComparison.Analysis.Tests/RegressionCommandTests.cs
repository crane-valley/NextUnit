using System.Diagnostics;
using System.Text.Json;
using BenchmarkSupport;
using NextUnit;

namespace SpeedComparison.Analysis.Tests;

public class RegressionCommandTests
{
    [Test]
    [Arguments("--startup")]
    [Arguments("--startup 0")]
    [Arguments("--startup +5")]
    [Arguments("--startup invalid")]
    [Arguments("--startup 101")]
    [Arguments("--startup 2 extra")]
    public async Task Startup_RejectsInvalidRoundsBeforeBuildingAsync(string args, CancellationToken cancellationToken)
    {
        using var directory = new TemporaryDirectory();
        await RunAsync(directory, args.Split(' '), "Expected --startup", cancellationToken);
        Assert.Empty(Directory.GetFileSystemEntries(directory.Root));
    }

    [Test]
    [Arguments("", "")]
    [Arguments("--history empty.jsonl", "")]
    [Arguments("--history missing.jsonl", "History file missing.jsonl was not found")]
    [Arguments("--history", "Expected exactly one value for --history")]
    [Arguments("--history empty.jsonl --history empty.jsonl", "Expected exactly one value for --history")]
    [Arguments("--histroy empty.jsonl", "Unknown option --histroy")]
    public async Task AnalyzeRegression_ValidatesHistoryBeforeWritingFilesAsync(string options, string expectedError, CancellationToken cancellationToken)
    {
        using var directory = new TemporaryDirectory();
        File.WriteAllText(directory.Resolve("empty.jsonl"), string.Empty);
        var result = SyntheticRuns.Result(SyntheticRuns.Samples(seed: 1));
        File.WriteAllText(directory.Resolve("result.json"), JsonSerializer.Serialize(result));

        var arguments = new List<string>
        {
            "--analyze-regression", "--result", "result.json", "--report", "report.md", "--record", "record.json"
        };
        arguments.AddRange(options.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        await RunAsync(directory, arguments, expectedError, cancellationToken);
        Assert.Equal(expectedError.Length == 0, File.Exists(directory.Resolve("report.md")));
        Assert.Equal(expectedError.Length == 0, File.Exists(directory.Resolve("record.json")));
    }

    [Test]
    [Arguments("123", "", true, false)]
    [Arguments("123", "456", true, false)]
    [Arguments("123", "123", false, false)]
    [Arguments("123", "123", true, true)]
    [Arguments("local-123", "", false, false)]
    [Arguments("local-123", "", true, true)]
    [Arguments("local-123", "", null, false)]
    public async Task ImplicitResultsMustMatchTheRunAndCommitAsync(
        string recordedId, string activeId, bool? sameCommit, bool allowed, CancellationToken cancellationToken)
    {
        using var directory = new TemporaryDirectory();
        File.WriteAllText(directory.Resolve("NextUnit.slnx"), string.Empty);
        var output = directory.Resolve(Path.Join("tools", "speed-comparison", "results"));
        Directory.CreateDirectory(output);
        var result = SyntheticRuns.Result(SyntheticRuns.Samples(1)) with { RunId = recordedId };
        if (sameCommit is null)
        {
            result = result with { Commit = "unknown" };
        }

        File.WriteAllText(Path.Join(output, "runtime-comparison.json"), JsonSerializer.Serialize(result));

        await RunAsync(directory, ["--analyze-regression", "--series", "pull-request"],
            allowed ? "" : "does not match", cancellationToken, start =>
            {
                start.Environment["GITHUB_RUN_ID"] = activeId;
                start.Environment["GIT_DIR"] = directory.Resolve("missing.git");
                start.Environment["GITHUB_SHA"] = sameCommit switch
                {
                    true => result.Commit,
                    false => new string('f', 40),
                    null => ""
                };
            });
        Assert.Equal(allowed, File.Exists(Path.Join(output, "REGRESSION_REPORT.md")));
        Assert.Equal(allowed, File.Exists(Path.Join(output, "history-record.json")));
    }

    [Test]
    [Arguments("--report", "./result.json")]
    [Arguments("--record", "history.jsonl")]
    [Arguments("--record", "report.md")]
    [Arguments("--assessment", "./result.json")]
    [Arguments("--assessment", "history.jsonl")]
    [Arguments("--assessment", "report.md")]
    [Arguments("--assessment", "record.json")]
    public async Task CollisionsPreserveInputsAsync(string option, string target, CancellationToken cancellationToken)
    {
        using var directory = new TemporaryDirectory();
        var result = JsonSerializer.Serialize(SyntheticRuns.Result(SyntheticRuns.Samples(1)));
        File.WriteAllText(directory.Resolve("result.json"), result);
        File.WriteAllText(directory.Resolve("history.jsonl"), string.Empty);
        string[] arguments = ["--analyze-regression", "--result", "result.json", "--history", "history.jsonl",
            "--report", "report.md", "--record", "record.json", "--assessment", "assessment.json"];
        arguments[Array.IndexOf(arguments, option) + 1] = target;
        await RunAsync(directory, arguments, "distinct paths", cancellationToken);
        Assert.Equal(result, File.ReadAllText(directory.Resolve("result.json")));
        Assert.Equal(string.Empty, File.ReadAllText(directory.Resolve("history.jsonl")));
        Assert.False(File.Exists(directory.Resolve("report.md")));
        Assert.False(File.Exists(directory.Resolve("record.json")));
        Assert.False(File.Exists(directory.Resolve("assessment.json")));
    }

    [Test]
    public async Task AssessmentCarriesTheGateDecisionForTheMeasuredRunAsync(CancellationToken cancellationToken)
    {
        using var directory = new TemporaryDirectory();
        var result = SyntheticRuns.Result(SyntheticRuns.Samples(seed: 1));
        File.WriteAllText(directory.Resolve("result.json"), JsonSerializer.Serialize(result));

        await RunAsync(directory, ["--analyze-regression", "--result", "result.json", "--series", "pull-request",
            "--report", "report.md", "--record", "record.json", "--assessment", "assessment.json"], "", cancellationToken);

        using var document = JsonDocument.Parse(File.ReadAllText(directory.Resolve("assessment.json")));
        var assessment = document.RootElement;
        Assert.Equal(result.RunId, assessment.GetProperty("RunId").GetString());
        Assert.Equal(result.Commit, assessment.GetProperty("Commit").GetString());
        Assert.Equal(result.GeneratedAtUtc, assessment.GetProperty("GeneratedAtUtc").GetDateTimeOffset());
        Assert.Equal("PullRequest", assessment.GetProperty("Series").GetString());
        Assert.Equal(RegressionGate.MinimumBaselineRuns, assessment.GetProperty("MinimumBaselineRuns").GetInt32());
        Assert.Equal(RegressionGate.MinimumComparableSamples, assessment.GetProperty("MinimumComparableSamples").GetInt32());
        Assert.Equal(0, assessment.GetProperty("BaselineRunCount").GetInt32());
        foreach (var name in new[] { "Assessments", "CrossModeAssessments" })
        {
            var row = assessment.GetProperty(name)[0];
            Assert.Equal("NextUnit", row.GetProperty("Framework").GetString());
            Assert.Equal("InsufficientBaseline", row.GetProperty("Verdict").GetString());
        }
        Assert.False(assessment.TryGetProperty("Record", out _));
    }

    [Test]
    public async Task ConfirmedRegressionExportsTheAssessmentBeforeFailingAsync(CancellationToken cancellationToken)
    {
        using var directory = new TemporaryDirectory();
        var history = SyntheticRuns.Baseline(10);
        history[^1] = SyntheticRuns.Record(
            SyntheticRuns.Samples(seed: 50, subjectMilliseconds: 375), "suspected",
            history[^1].GeneratedAtUtc, RegressionVerdict.Suspected);
        var result = SyntheticRuns.Result(SyntheticRuns.Samples(seed: 100, subjectMilliseconds: 375));
        File.WriteAllLines(directory.Resolve("history.jsonl"), history.Select(PerformanceHistoryStore.Serialize));
        File.WriteAllText(directory.Resolve("result.json"), JsonSerializer.Serialize(result));

        await RunAsync(directory, ["--analyze-regression", "--result", "result.json", "--history", "history.jsonl",
            "--report", "report.md", "--record", "record.json", "--assessment", "assessment.json"],
            "A performance regression was confirmed", cancellationToken);

        using var document = JsonDocument.Parse(File.ReadAllText(directory.Resolve("assessment.json")));
        var assessment = document.RootElement;
        Assert.Equal("Baseline", assessment.GetProperty("Series").GetString());
        Assert.Equal("Confirmed", assessment.GetProperty("Assessments")[0].GetProperty("Verdict").GetString());
        Assert.Equal("Suspected", assessment.GetProperty("CrossModeAssessments")[0].GetProperty("Verdict").GetString());
        foreach (var name in new[] { "Assessments", "CrossModeAssessments" })
        {
            var row = assessment.GetProperty(name)[0];
            Assert.Equal(result.Rounds, row.GetProperty("CurrentSampleCount").GetInt32());
            Assert.Equal(history.Count, row.GetProperty("BaselineRunCount").GetInt32());
            Assert.True(row.GetProperty("CurrentNormalizedMedian").GetDouble() > row.GetProperty("BaselineNormalizedMedian").GetDouble());
            Assert.True(row.GetProperty("RelativeChange").GetDouble() >= RegressionGate.MinimumRelativeChange);
            Assert.True(row.GetProperty("BaselineRobustDeviation").GetDouble() >= 0);
            Assert.True(row.GetProperty("RegressionProbability").GetDouble() < RegressionGate.SignificanceLevel);
            Assert.True(row.GetProperty("ImprovementProbability").GetDouble() > RegressionGate.SignificanceLevel);
        }
    }

    [Test]
    public async Task CannotAppendARecordToItselfAsync(CancellationToken cancellationToken)
    {
        using var directory = new TemporaryDirectory();
        var record = PerformanceHistoryStore.Serialize(SyntheticRuns.Baseline(1).Single());
        File.WriteAllText(directory.Resolve("record.json"), record);
        await RunAsync(directory, ["--append-history", "--record", "record.json", "--history", "./record.json"],
            "distinct paths", cancellationToken);
        Assert.Equal(record, File.ReadAllText(directory.Resolve("record.json")));
    }

    private static async Task RunAsync(TemporaryDirectory directory, IEnumerable<string> arguments, string expectedError,
        CancellationToken cancellationToken, Action<ProcessStartInfo>? configure = null)
    {
        var command = File.ReadAllText(Path.Join(AppContext.BaseDirectory, "benchmark-command.txt")).Trim();
        Assert.True(File.Exists(command), $"Missing benchmark command at '{command}'.");
        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory.Root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList = { command }
        };
        configure?.Invoke(startInfo);
        foreach (var option in arguments)
        {
            startInfo.ArgumentList.Add(option);
        }

        var (exitCode, output, stderr, _) = await BenchmarkProcess.RunAsync(
            startInfo, TimeSpan.FromSeconds(30), cancellationToken);
        var success = expectedError.Length == 0;
        Assert.Equal(success ? 0 : 1, exitCode, stderr + output);
        if (!success)
        {
            Assert.Contains(expectedError, stderr);
        }
    }
}
