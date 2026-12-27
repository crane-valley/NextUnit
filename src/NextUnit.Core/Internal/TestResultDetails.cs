using System.Diagnostics;
using NextUnit.Core;

namespace NextUnit.Internal;

internal readonly record struct TestResultDetails(
    string? Output, IReadOnlyList<Artifact>? Artifacts, DateTimeOffset StartTime, TimeSpan Duration)
{
    public bool WasExecuted => StartTime != default;
    public DateTimeOffset EndTime => StartTime + Duration;
}

// The result spans every attempt, retry delay and cleanup.
internal readonly struct TestExecutionTimer()
{
    private readonly DateTimeOffset _startTime = DateTimeOffset.UtcNow;
    private readonly long _startTimestamp = Stopwatch.GetTimestamp();

    public TestResultDetails Capture(TestOutputCapture output, ITestContext context) =>
        DiagnosticPolicy.Shared
            ? new(null, null, _startTime, Stopwatch.GetElapsedTime(_startTimestamp))
            : new(output.GetOutput(), context.Artifacts, _startTime, Stopwatch.GetElapsedTime(_startTimestamp));
}
