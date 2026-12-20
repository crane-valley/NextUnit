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
        File.WriteAllText(directory.Resolve("NextUnit.slnx"), string.Empty);
        File.WriteAllText(directory.Resolve("empty.jsonl"), string.Empty);
        var result = SyntheticRuns.Result(SyntheticRuns.Samples(seed: 1));
        File.WriteAllText(directory.Resolve("result.json"), JsonSerializer.Serialize(result));

        var command = File.ReadAllText(Path.Join(AppContext.BaseDirectory, "benchmark-command.txt")).Trim();
        Assert.True(File.Exists(command), $"Missing benchmark command at '{command}'.");
        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory.Root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList =
            {
                command, "--analyze-regression", "--result", "result.json",
                "--report", "report.md", "--record", "record.json"
            }
        };
        foreach (var option in options.Split(' ', StringSplitOptions.RemoveEmptyEntries))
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

        Assert.Equal(success, File.Exists(directory.Resolve("report.md")));
        Assert.Equal(success, File.Exists(directory.Resolve("record.json")));
    }
}
