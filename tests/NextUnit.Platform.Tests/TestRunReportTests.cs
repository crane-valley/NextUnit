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
            await report.ObserveAsync(Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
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
                    report.ObserveAsync(Task.FromException(new FormatException()), CancellationToken.None));
            }
            await report.ObserveAsync(Task.CompletedTask, CancellationToken.None);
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
            Assert.Throws<IOException>(() => ReportFile.Write(path, _ => File.WriteAllText(path, "other")));
            Assert.Equal("other", File.ReadAllText(path));
            Assert.Single(directory.GetFiles());
        }
        finally
        {
            File.Delete(path);
            directory.Delete();
        }
    }

    private static string NewPath() => Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
}
