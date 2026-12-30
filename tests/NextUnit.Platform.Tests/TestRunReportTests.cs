using System.Text.Json;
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
            await report.ObserveAsync(() => Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
            {
                for (var i = 0; i < 251; i++)
                {
                    report.Record(new SharedTestResult(test, TestOutcome.Passed, default));
                    report.RecordDetailed(new SharedTestResult(test, TestOutcome.Error, default),
                        typeof(FormatException).FullName, longMessage, test.MethodMetadata);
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
    [Arguments(true, true, "Test discovery and session teardown failed")]
    [Arguments(false, true, "Session setup and session teardown failed")]
    [Arguments(true, false, "Test discovery failed (run interrupted)")]
    [Arguments(false, false, "Session setup failed (run interrupted)")]
    public async Task StartupFailures_PreserveOtherErrorsAsync(bool discovery, bool teardownFailed, string title)
    {
        var path = NewPath();
        var html = Path.ChangeExtension(path, ".html");
        try
        {
            var report = new TestRunReport(path, html);
            var phase = discovery ? TestRunReport.StartupFailure.Discovery : TestRunReport.StartupFailure.Setup;
            await report.ObserveAsync(() => Task.CompletedTask, CancellationToken.None, phase);
            await report.ObserveAsync(() => Task.CompletedTask, CancellationToken.None);
            report.Complete(teardownFailed ? true : null);

            using var json = JsonDocument.Parse(File.ReadAllBytes(path));
            Assert.False(json.RootElement.GetProperty("completed").GetBoolean());
            Assert.Equal(discovery ? "discovery" : "setup", json.RootElement.GetProperty("startupFailure").GetString());
            Assert.Equal(teardownFailed ? JsonValueKind.True : JsonValueKind.Null,
                json.RootElement.GetProperty("sessionFailed").ValueKind);
            Assert.Contains($"<title>{title} · NextUnit</title>", File.ReadAllText(html));
        }
        finally
        {
            File.Delete(path);
            File.Delete(html);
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
            report.RecordDetailed(new SharedTestResult(test, TestOutcome.Error, default),
                typeof(InvalidOperationException).FullName, "failure", test.MethodMetadata);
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
            var run = report.ObserveAsync(() =>
            {
                report.RecordDetailed(new SharedTestResult(test, TestOutcome.Error, default),
                    typeof(FormatException).FullName, "\udc00 message", test.MethodMetadata);
                report.Complete(sessionFailed: false);
                return pending.Task;
            }, CancellationToken.None);
            report.RecordDetailed(new SharedTestResult(test, TestOutcome.Error, default),
                typeof(FormatException).FullName, "late", test.MethodMetadata);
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
    public async Task Html_EncodesUntrustedDataAndSurvivesAJsonCollisionAsync()
    {
        var json = NewPath();
        var html = Path.ChangeExtension(json, ".html");
        try
        {
            var report = new TestRunReport(json, html);
            const string payload = "<script>alert(1)</script>";
            var test = new TestCaseDescriptor
            {
                Id = new TestCaseId(payload),
                TestMethod = static (_, _) => Task.CompletedTask,
                MethodMetadata = new TestMethodMetadata { FilePath = "My  Tests/" + payload + ".cs", LineNumber = 7 }
            };
            await report.ObserveAsync(() => Task.CompletedTask, CancellationToken.None);
            report.RecordDetailed(new SharedTestResult(test, TestOutcome.Error, default),
                typeof(FormatException).FullName, payload, test.MethodMetadata);
            report.Record(new SharedTestResult(test, TestOutcome.Passed, default));
            File.WriteAllText(json, "taken");
            Assert.Throws<IOException>(() => report.Complete(sessionFailed: false));
            Assert.Equal("taken", File.ReadAllText(json));
            var page = File.ReadAllText(html);
            Assert.False(page.Contains("<script", StringComparison.OrdinalIgnoreCase));
            Assert.Contains("<bdi>My  Tests/&lt;script&gt;", page);
            Assert.Contains("bdi { white-space:pre-wrap }", page);
            Assert.Contains("line 7", page);
            Assert.Contains("default-src 'none'", page);
            Assert.Contains("--nextunit-replay", page);
        }
        finally
        {
            File.Delete(json);
            File.Delete(html);
        }
    }

    [Test]
    [Arguments(0, false, false, "No results")]
    [Arguments(1, false, false, "All tests skipped")]
    [Arguments(1, true, false, "Run interrupted")]
    [Arguments(1, false, true, "Session teardown failed")]
    public async Task Html_IncompleteAndSkippedRunsNeverClaimSuccessAsync(int count, bool interrupted, bool failed, string verdict)
    {
        var html = Path.ChangeExtension(NewPath(), ".html");
        try
        {
            var report = new TestRunReport(null, html);
            await report.ObserveAsync(() => Task.CompletedTask, CancellationToken.None);
            if (count != 0)
            {
                var test = new TestCaseDescriptor { Id = new TestCaseId("Case") };
                report.Record(new SharedTestResult(test, TestOutcome.Skipped, default));
            }

            report.Complete(interrupted ? null : failed);
            var page = File.ReadAllText(html);
            Assert.Contains(verdict, page);
            Assert.DoesNotContainSubstring("Tests passed", page);
        }
        finally
        {
            File.Delete(html);
        }
    }

    [Test]
    public async Task Html_CapsFailuresAndOtherResultsSeparatelyAsync()
    {
        var html = Path.ChangeExtension(NewPath(), ".html");
        try
        {
            var report = new TestRunReport(null, html);
            await report.ObserveAsync(() => Task.CompletedTask, CancellationToken.None);
            for (var i = 0; i < 1002; i++)
            {
                var test = new TestCaseDescriptor { Id = new TestCaseId($"Case{i}") };
                report.Record(new SharedTestResult(test, TestOutcome.Passed, default));
                report.RecordDetailed(new SharedTestResult(test, TestOutcome.Error, default),
                    typeof(InvalidOperationException).FullName, "failure", test.MethodMetadata);
            }

            report.Complete(sessionFailed: false);
            var page = File.ReadAllText(html);
            Assert.Contains("2004 results", page);
            Assert.Contains("2 additional failures or errors omitted", page);
            Assert.Contains("2 additional passed or skipped results omitted", page);
            Assert.Contains("Case999", page);
            Assert.DoesNotContainSubstring("Case1000", page);
        }
        finally
        {
            File.Delete(html);
        }
    }

    [Test]
    [Arguments(false, "Tests failed (run interrupted)")]
    [Arguments(true, "Tests and session teardown failed (run interrupted)")]
    public async Task Html_InterruptedRunKeepsFailuresVisibleAndOmitsOversizedPassingUidsAsync(bool teardownFailed, string verdict)
    {
        var html = Path.ChangeExtension(NewPath(), ".html");
        try
        {
            var report = new TestRunReport(null, html);
            await Assert.ThrowsAsync<FormatException>(() =>
                report.ObserveAsync(() => Task.FromException(new FormatException()), CancellationToken.None));
            var limit = new string('x', 4096);
            var atLimit = new TestCaseDescriptor { Id = new TestCaseId(limit) };
            var tooLong = new TestCaseDescriptor { Id = new TestCaseId("Y" + limit) };
            report.Record(new SharedTestResult(atLimit, TestOutcome.Passed, default));
            report.Record(new SharedTestResult(tooLong, TestOutcome.Skipped, default));
            var failed = new TestCaseDescriptor { Id = new TestCaseId("Broken") };
            report.RecordDetailed(new SharedTestResult(failed, TestOutcome.Error, default),
                typeof(FormatException).FullName, "failure", failed.MethodMetadata);
            report.Complete(sessionFailed: teardownFailed);
            var page = File.ReadAllText(html);
            Assert.Contains(verdict, page);
            Assert.Contains("Incomplete results", page);
            Assert.Contains("Broken", page);
            Assert.Contains("Long UID omitted", page);
            Assert.Contains($"<bdi>{limit}</bdi>", page);
            Assert.DoesNotContainSubstring("<bdi>Yx", page);
        }
        finally
        {
            File.Delete(html);
        }
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Html_CollisionPreservesExistingFilesAndReportsAllWriteFailuresAsync(bool blockJson)
    {
        var json = NewPath();
        var html = Path.ChangeExtension(json, ".html");
        try
        {
            var report = new TestRunReport(json, html);
            await report.ObserveAsync(() => Task.CompletedTask, CancellationToken.None);
            File.WriteAllText(html, "html taken");
            if (blockJson)
            {
                File.WriteAllText(json, "json taken");
                var error = Assert.Throws<AggregateException>(() => report.Complete(sessionFailed: false));
                Assert.Equal(2, error.InnerExceptions.Count);
                Assert.Equal("json taken", File.ReadAllText(json));
            }
            else
            {
                Assert.Throws<IOException>(() => report.Complete(sessionFailed: false));
                using var parsed = JsonDocument.Parse(File.ReadAllBytes(json));
                Assert.True(parsed.RootElement.GetProperty("completed").GetBoolean());
            }

            Assert.Equal("html taken", File.ReadAllText(html));
        }
        finally
        {
            File.Delete(json);
            File.Delete(html);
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
            using var cancellation = new CancellationTokenSource();
            Assert.Throws<OperationCanceledException>(() => ReportFile.Write(path, stream =>
            {
                stream.Write(new byte[16 * 1024]);
                stream.Flush();
                cancellation.Cancel();
                cancellation.Token.ThrowIfCancellationRequested();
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
