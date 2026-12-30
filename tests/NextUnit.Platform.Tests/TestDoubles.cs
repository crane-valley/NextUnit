using System.Collections.Concurrent;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Messages;
using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

internal sealed class RecordingSink : ITestExecutionSink
{
    private readonly object _lock = new();

    public List<TestCaseDescriptor> Passed { get; } = [];
    public List<TestCaseDescriptor> Skipped { get; } = [];
    public List<(TestCaseDescriptor Test, Exception Exception)> Errors { get; } = [];
    public List<(TestCaseDescriptor Test, AssertionFailedException Exception)> Failed { get; } = [];

    public List<TestResultDetails> Reports { get; } = [];

    public Task ReportPassedAsync(TestCaseDescriptor test, TestResultDetails details = default)
    {
        lock (_lock)
        {
            Passed.Add(test);
            Reports.Add(details);
        }

        return Task.CompletedTask;
    }

    public Task ReportFailedAsync(TestCaseDescriptor test, AssertionFailedException ex, TestResultDetails details = default)
    {
        lock (_lock)
        {
            Failed.Add((test, ex));
            Reports.Add(details);
        }

        return Task.CompletedTask;
    }

    public Task ReportErrorAsync(TestCaseDescriptor test, Exception ex, TestResultDetails details = default)
    {
        lock (_lock)
        {
            Errors.Add((test, ex));
            Reports.Add(details);
        }

        return Task.CompletedTask;
    }

    public Task ReportSkippedAsync(TestCaseDescriptor test, TestResultDetails details = default)
    {
        lock (_lock)
        {
            Skipped.Add(test);
            Reports.Add(details);
        }

        return Task.CompletedTask;
    }
}

internal sealed class ThrowingReportSink(CancellationToken cancellationToken = default) : ITestExecutionSink
{
    private int _errorReportAttempts;

    public int ErrorReportAttempts => Volatile.Read(ref _errorReportAttempts);

    public Task ReportPassedAsync(TestCaseDescriptor test, TestResultDetails details = default) => Task.CompletedTask;

    public Task ReportFailedAsync(TestCaseDescriptor test, AssertionFailedException ex, TestResultDetails details = default) => Task.CompletedTask;

    public Task ReportErrorAsync(TestCaseDescriptor test, Exception ex, TestResultDetails details = default)
    {
        Interlocked.Increment(ref _errorReportAttempts);
        cancellationToken.ThrowIfCancellationRequested();
        throw new InvalidOperationException("sink is down");
    }

    public Task ReportSkippedAsync(TestCaseDescriptor test, TestResultDetails details = default) => Task.CompletedTask;
}

internal sealed class NullServiceProvider : IServiceProvider
{
    public object? GetService(Type serviceType) => null;
}

internal sealed class RecordingMessageBus : IMessageBus
{
    private readonly ConcurrentQueue<TestNodeUpdateMessage> _testNodeUpdates = new();

    public IReadOnlyList<TestNodeUpdateMessage> TestNodeUpdates => _testNodeUpdates.ToArray();

    public Task PublishAsync(IDataProducer dataProducer, IData data)
    {
        if (data is TestNodeUpdateMessage update)
        {
            _testNodeUpdates.Enqueue(update);
        }

        return Task.CompletedTask;
    }
}
