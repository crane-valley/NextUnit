using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace BenchmarkSupport;

internal static class BenchmarkProcess
{
    public static TimeSpan BuildTimeout => ReadTimeout("NEXTUNIT_BENCHMARK_BUILD_TIMEOUT_SECONDS", 900);
    public static TimeSpan RunTimeout => ReadTimeout("NEXTUNIT_BENCHMARK_RUN_TIMEOUT_SECONDS", 120);

    private static TimeSpan ReadTimeout(string name, int fallback)
    {
        var raw = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrEmpty(raw))
        {
            return TimeSpan.FromSeconds(fallback);
        }
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) ||
            seconds is < 1 or > 86400)
        {
            throw new ArgumentException($"{name} must be a whole number of seconds from 1 to 86400.");
        }
        return TimeSpan.FromSeconds(seconds);
    }

    public static async Task<(int ExitCode, string Output, string Error, TimeSpan Elapsed)> RunAsync(
        ProcessStartInfo startInfo, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        if (!startInfo.RedirectStandardOutput || !startInfo.RedirectStandardError)
        {
            throw new ArgumentException("Redirect both standard output and standard error for benchmark processes.", nameof(startInfo));
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        var start = Stopwatch.GetTimestamp();
        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start {startInfo.FileName}.");
        var output = new StringBuilder();
        var error = new StringBuilder();
        Task streams = Task.CompletedTask;
        try
        {
            var stdout = process.StandardOutput;
            var stderr = process.StandardError;
            streams = Task.WhenAll(CaptureAsync(stdout, output, deadline.Token), CaptureAsync(stderr, error, deadline.Token));
            await process.WaitForExitAsync(deadline.Token);
            var elapsed = Stopwatch.GetElapsedTime(start);
            // An inherited pipe can stay open even after the immediate child exits.
            await streams.WaitAsync(deadline.Token);
            return (process.ExitCode, output.ToString(), error.ToString(), elapsed);
        }
        catch (Exception ex)
        {
            var timedOut = ex is OperationCanceledException && deadline.IsCancellationRequested;
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    using var cleanupDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    await process.WaitForExitAsync(cleanupDeadline.Token);
                }
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
                // The child exited between the status check and the kill request.
            }
            catch (Exception cleanup) when (cleanup is System.ComponentModel.Win32Exception or AggregateException or OperationCanceledException)
            {
                throw new InvalidOperationException($"Could not stop {startInfo.FileName} (PID {process.Id}).",
                    new AggregateException(ex, cleanup));
            }
            finally
            {
                // Each reader owns its stream until its last pending read returns.
                await Task.WhenAny(streams, Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None));
                _ = streams.ContinueWith(static task => _ = task.Exception, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }

            if (!timedOut)
            {
                throw;
            }
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException(
                $"{startInfo.FileName} (PID {process.Id}) exceeded the {timeout} process deadline.\n" +
                $"Last stdout:\n{Tail(output)}\nLast stderr:\n{Tail(error)}", ex);
        }
    }

    private static async Task CaptureAsync(StreamReader reader, StringBuilder destination, CancellationToken token)
    {
        using var owned = reader;
        var buffer = new char[4096];
        while (await reader.ReadAsync(buffer, token) is > 0 and var count)
        {
            lock (destination)
            {
                destination.Append(buffer, 0, count);
            }
        }
    }

    private static string Tail(StringBuilder destination)
    {
        lock (destination)
        {
            var length = Math.Min(destination.Length, 1024);
            return destination.ToString(destination.Length - length, length);
        }
    }
}
