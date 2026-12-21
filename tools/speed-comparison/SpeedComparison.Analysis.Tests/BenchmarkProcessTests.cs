using System.Diagnostics;
using BenchmarkSupport;
using NextUnit;

namespace SpeedComparison.Analysis.Tests;

public sealed class BenchmarkProcessTests
{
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
