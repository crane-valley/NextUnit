using System.Text.Json;
using Microsoft.Testing.Platform.Extensions.Messages;
using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

public sealed class TestRunReportTests
{
    [Test]
    public async Task ConcurrentResults_KeepCountsAndBoundedMessagesAsync()
    {
        var path = NewPath();
        try
        {
            var report = new TestRunReport(path);
            var test = new TestCaseDescriptor
            {
                Id = new TestCaseId("Case"),
                TestMethod = static (_, _) => Task.CompletedTask,
                MethodMetadata = new TestMethodMetadata { FilePath = "../outside.cs", LineNumber = 2 }
            };
            var longMessage = new string('a', 4095) + "\U0001F681";
            var error = new ErrorTestNodeStateProperty(new FormatException(longMessage));
            await report.ObserveAsync(() => Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
            {
                for (var i = 0; i < 251; i++)
                {
                    report.Record(test, PassedTestNodeStateProperty.CachedInstance, default, null);
                    report.Record(test, error, default, longMessage);
                }
            }))), CancellationToken.None);
            Assert.False(File.Exists(path));
            report.Complete(sessionFailed: false);
            report.Complete(sessionFailed: true);

            using var json = JsonDocument.Parse(File.ReadAllBytes(path));
            var summary = json.RootElement.GetProperty("summary");
            Assert.Equal(2008, summary.GetProperty("total").GetInt32());
            Assert.Equal(1004, summary.GetProperty("errors").GetInt32());
            Assert.Equal(4, summary.GetProperty("omittedFailures").GetInt32());
            var failures = json.RootElement.GetProperty("failures");
            Assert.Equal(1000, failures.GetArrayLength());
            Assert.True(failures[0].GetProperty("truncated").GetBoolean());
            Assert.Equal(new string('a', 4095), failures[0].GetProperty("message").GetString());
            Assert.False(failures[0].TryGetProperty("location", out _));
            Assert.True(json.RootElement.GetProperty("completed").GetBoolean());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task InterruptedRuns_NeverLookCompleteAsync(bool sessionFailure)
    {
        var path = NewPath();
        try
        {
            var report = new TestRunReport(path);
            if (!sessionFailure)
            {
                await Assert.ThrowsAsync<FormatException>(() =>
                    report.ObserveAsync(() => Task.FromException(new FormatException()), CancellationToken.None));
            }
            await report.ObserveAsync(() => Task.CompletedTask, CancellationToken.None);
            var test = new TestCaseDescriptor { Id = new TestCaseId("Synthetic") };
            report.Record(test, new ErrorTestNodeStateProperty(new InvalidOperationException()), default, "failure");
            report.Complete(sessionFailure);

            using var json = JsonDocument.Parse(File.ReadAllBytes(path));
            Assert.False(json.RootElement.GetProperty("completed").GetBoolean());
            Assert.Equal(sessionFailure, json.RootElement.GetProperty("sessionFailed").GetBoolean());
            var error = json.RootElement.GetProperty("failures")[0];
            Assert.False(error.GetProperty("replayable").GetBoolean());
            Assert.Equal("unavailable", error.GetProperty("selection").GetString());
            Assert.Equal(JsonValueKind.Null, error.GetProperty("uid").ValueKind);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task FailedInterruptedWrite_PreservesCancellationAndFailsSubsequentCloseAsync()
    {
        var path = NewPath();
        try
        {
            File.WriteAllText(path, "occupied");
            var report = new TestRunReport(path);
            var token = new CancellationToken(canceled: true);
            await Assert.ThrowsAsync<TaskCanceledException>(() =>
                report.ObserveAsync(() => Task.FromCanceled(token), token));
            var error = Assert.Throws<IOException>(() => report.Complete(sessionFailed: false));
            Assert.True(error.InnerException is IOException);
            Assert.Equal("occupied", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task CancelledRequest_ReportsEvenWhenHostDoesNotCloseSessionAsync()
    {
        var path = NewPath();
        var token = new CancellationToken(canceled: true);
        try
        {
            var report = new TestRunReport(path);
            var error = await Assert.ThrowsAsync<TaskCanceledException>(() =>
                report.ObserveAsync(() => Task.FromCanceled(token), token));
            Assert.Equal(token, error.CancellationToken);
            using var json = JsonDocument.Parse(File.ReadAllBytes(path));
            Assert.False(json.RootElement.GetProperty("completed").GetBoolean());
            Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("sessionFailed").ValueKind);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task EarlyClose_PublishesOnlyFinishedResultsWithoutAliasingMalformedUidsAsync()
    {
        var path = NewPath();
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var report = new TestRunReport(path);
            var test = new TestCaseDescriptor
            {
                Id = new TestCaseId("Case\ud800"),
                TestMethod = static (_, _) => Task.CompletedTask
            };
            var error = new ErrorTestNodeStateProperty(new FormatException());
            var run = report.ObserveAsync(() =>
            {
                report.Record(test, error, default, "\udc00 message");
                report.Complete(sessionFailed: false);
                return pending.Task;
            }, CancellationToken.None);
            report.Record(test, error, default, "late");
            pending.SetResult();
            await run;

            using var json = JsonDocument.Parse(File.ReadAllBytes(path));
            Assert.False(json.RootElement.GetProperty("completed").GetBoolean());
            var failures = json.RootElement.GetProperty("failures");
            Assert.Equal(1, failures.GetArrayLength());
            Assert.Equal(1, json.RootElement.GetProperty("summary").GetProperty("total").GetInt32());
            Assert.Equal(JsonValueKind.Null, failures[0].GetProperty("uid").ValueKind);
            Assert.Equal("\ufffd message", failures[0].GetProperty("message").GetString());
        }
        finally
        {
            pending.TrySetResult();
            File.Delete(path);
        }
    }

    [Test]
    public async Task ConcurrentPublication_OneWriterWinsAsync()
    {
        var path = NewPath();
        try
        {
            var outcomes = await Task.WhenAll(Enumerable.Range(1, 8).Select(value => Task.Run(() =>
            {
                try
                {
                    ReportFile.Write(path, stream => stream.WriteByte((byte)value));
                    return value;
                }
                catch (IOException)
                {
                    return 0;
                }
            })));

            var winner = Assert.Single(outcomes.Where(value => value != 0));
            Assert.Equal((byte)winner, Assert.Single(File.ReadAllBytes(path)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void FailedWrite_NeverPublishesPartialDataOrOverwritesAnotherWriter()
    {
        var directory = Directory.CreateTempSubdirectory();
        var path = Path.Combine(directory.FullName, "report.json");
        try
        {
            Assert.Throws<FormatException>(() => ReportFile.Write(path, stream =>
            {
                stream.WriteByte(1);
                throw new FormatException();
            }));
            Assert.Empty(directory.GetFiles());
            var claim = path + ".lock";
            File.WriteAllText(claim, "owned");
            Assert.Throws<IOException>(() => ReportFile.Write(path, stream => stream.WriteByte(1)));
            Assert.False(File.Exists(path));
            Assert.Equal("owned", File.ReadAllText(claim));
            File.Delete(claim);
            Assert.Throws<IOException>(() => ReportFile.Write(path, _ => File.WriteAllText(path, "other")));
            Assert.Equal("other", File.ReadAllText(path));
            Assert.Single(directory.GetFiles());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static string NewPath() => Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
}
