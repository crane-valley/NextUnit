namespace NextUnit.Internal;

/// <summary>
/// The complete set of result data that may cross the shared diagnostics boundary.
/// </summary>
internal readonly struct SharedTestResult(
    TestCaseDescriptor test, TestOutcome outcome, TestResultDetails details, bool includeClassName = false)
{
    public TestIdentity Identity { get; } = new(test);
    public TestOutcome Outcome { get; } = outcome;
    public DateTimeOffset StartTime { get; } = details.StartTime;
    public TimeSpan Duration { get; } = details.Duration;
    public string? ClassName { get; } = includeClassName ? test.TestClass.FullName ?? test.TestClass.Name : null;

    public bool WasExecuted => StartTime != default;
    public string? Reason => Outcome == TestOutcome.Passed ? null : DiagnosticPolicy.Omitted;
}

/// <summary>
/// Separates execution data from what a result publisher can observe in shared mode.
/// </summary>
internal abstract class TestResultSink(bool includeClassName = false) : ITestExecutionSink
{
    public Task ReportPassedAsync(TestCaseDescriptor test, TestResultDetails details = default) =>
        Report(test, TestOutcome.Passed, details);

    public Task ReportFailedAsync(TestCaseDescriptor test, AssertionFailedException ex, TestResultDetails details = default) =>
        Report(test, TestOutcome.Failed, details, ex);

    public Task ReportErrorAsync(TestCaseDescriptor test, Exception ex, TestResultDetails details = default) =>
        Report(test, TestOutcome.Error, details, ex);

    public Task ReportSkippedAsync(TestCaseDescriptor test, TestResultDetails details = default) =>
        Report(test, TestOutcome.Skipped, details);

    // Project synchronously so an asynchronous publisher cannot retain the input via its state machine.
    private Task Report(TestCaseDescriptor test, TestOutcome outcome, TestResultDetails details, Exception? error = null)
    {
        var result = new SharedTestResult(test, outcome, details, includeClassName);
        return DiagnosticPolicy.Shared
            ? PublishSharedAsync(result)
            : PublishDetailedAsync(result, test, details, error);
    }

    protected abstract Task PublishSharedAsync(SharedTestResult result);

    protected abstract Task PublishDetailedAsync(
        SharedTestResult result, TestCaseDescriptor test, TestResultDetails details, Exception? error);
}
