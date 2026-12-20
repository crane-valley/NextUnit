using System.Diagnostics;
using System.Text.Json;
using NextUnit;

namespace SpeedComparison.Analysis.Tests;

public class RegressionCommandTests
{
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
    [Arguments("--report", "./result.json")]
    [Arguments("--record", "history.jsonl")]
    [Arguments("--record", "report.md")]
    public async Task CollisionsPreserveInputsAsync(string option, string target, CancellationToken cancellationToken)
    {
        using var directory = new TemporaryDirectory();
        var result = JsonSerializer.Serialize(SyntheticRuns.Result(SyntheticRuns.Samples(1)));
        File.WriteAllText(directory.Resolve("result.json"), result);
        File.WriteAllText(directory.Resolve("history.jsonl"), string.Empty);
        string[] arguments = ["--analyze-regression", "--result", "result.json", "--history", "history.jsonl",
            "--report", "report.md", "--record", "record.json"];
        arguments[Array.IndexOf(arguments, option) + 1] = target;
        await RunAsync(directory, arguments, "distinct paths", cancellationToken);
        Assert.Equal(result, File.ReadAllText(directory.Resolve("result.json")));
        Assert.Equal(string.Empty, File.ReadAllText(directory.Resolve("history.jsonl")));
        Assert.False(File.Exists(directory.Resolve("report.md")));
        Assert.False(File.Exists(directory.Resolve("record.json")));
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

    private static async Task RunAsync(TemporaryDirectory directory, IEnumerable<string> arguments, string expectedError, CancellationToken cancellationToken)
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
        foreach (var option in arguments)
        {
            startInfo.ArgumentList.Add(option);
        }

        using var process = Process.Start(startInfo)!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }

        var stderr = await error;
        var success = expectedError.Length == 0;
        Assert.Equal(success ? 0 : 1, process.ExitCode, stderr + await output);
        if (!success)
        {
            Assert.Contains(expectedError, stderr);
        }
    }
}
