using System.Diagnostics;
using BenchmarkSupport;
using NextUnit;

namespace SpeedComparison.Analysis.Tests;

public sealed class BenchmarkProcessTests
{
    [Test]
    [NotInParallel]
    public void DeadlineToleratesOuterWhitespaceAndRejectsInvalidSeconds()
    {
        const string name = "NEXTUNIT_BENCHMARK_RUN_TIMEOUT_SECONDS";
        var original = Environment.GetEnvironmentVariable(name);
        try
        {
            Environment.SetEnvironmentVariable(name, " 120 ");
            Assert.Equal(TimeSpan.FromSeconds(120), BenchmarkProcess.RunTimeout);
            foreach (var invalid in new[] { "-1", "0", "86401", "12 0", "0.5" })
            {
                Environment.SetEnvironmentVariable(name, invalid);
                Assert.Throws<ArgumentException>(() => _ = BenchmarkProcess.RunTimeout);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, original);
        }
    }

    [Test]
    public async Task DeadlineStopsABlockedChildAsync(CancellationToken cancellationToken)
    {
        var command = new ProcessStartInfo(OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        if (OperatingSystem.IsWindows())
        {
            command.ArgumentList.Add("/d");
            command.ArgumentList.Add("/c");
            command.ArgumentList.Add("echo waiting& set /p value=");
        }
        else
        {
            command.ArgumentList.Add("-c");
            command.ArgumentList.Add("echo waiting; read value");
        }

        var timeout = await Assert.ThrowsAsync<TimeoutException>(() =>
            BenchmarkProcess.RunAsync(command, TimeSpan.FromSeconds(2), cancellationToken));
        Assert.Contains("process deadline", timeout.Message);
        Assert.Contains("waiting", timeout.Message);
    }

    [Test]
    public async Task MissingRedirectsAreRejectedBeforeStartingAsync()
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            BenchmarkProcess.RunAsync(new ProcessStartInfo("missing-executable"), TimeSpan.FromSeconds(1)));
    }

    [Test]
    public async Task CancelledCallDoesNotStartAChildAsync()
    {
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            BenchmarkProcess.RunAsync(new ProcessStartInfo("missing-executable"), TimeSpan.FromSeconds(1), new CancellationToken(true)));
    }
}
