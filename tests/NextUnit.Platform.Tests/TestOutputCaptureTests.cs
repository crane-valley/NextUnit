using NextUnit.Core;
using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

public sealed class TestOutputCaptureTests
{
    private const string Variable = "NEXTUNIT_MAX_OUTPUT_CHARS";
    private const string Marker = "[NextUnit] Test output truncated.";
    private static readonly string _newline = Environment.NewLine;

    [Test]
    public void ExactFit_IncludesLineEndingsAndWaitsForOverflow()
    {
        var output = TestOutputCapture.Create(2 + 2 * _newline.Length);
        output.WriteLine("a");
        output.WriteLine("{0}", "b");
        var initial = output.GetOutput();
        Assert.Equal($"a{_newline}b{_newline}", initial);

        output.WriteLine(string.Empty);
        output.WriteLine("discarded");
        Assert.Equal($"{initial}{Marker}{_newline}", output.GetOutput());
    }

    [Test]
    [Arguments("a\U0001F680b", 2, "a")]
    [Arguments("a\U0001F680b", 3, "a\U0001F680")]
    [Arguments("a\r\nb", 2, "a")]
    [Arguments("\U0001F680", 1, "")]
    [Arguments("abc", 3, "abc")]
    public void PartialLine_EndsAtACompleteBoundary(string text, int limit, string prefix)
    {
        var output = TestOutputCapture.Create(limit);
        output.WriteLine(text);
        var expected = prefix.Length == 0 ? "" : prefix + _newline;
        Assert.Equal($"{expected}{Marker}{_newline}", output.GetOutput());
    }

    [Test]
    public void SuppressedOutput_StillReportsFormattingErrors()
    {
        foreach (var limit in new[] { 0, 1 })
        {
            ITestOutput output = TestOutputCapture.Create(limit);
            output.WriteLine("already over the limit");
            Assert.Throws<FormatException>(() => output.WriteLine("{1}", 42));
        }
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(int.MaxValue)]
    public void SharedOutput_DiscardsUserAndRetryTextWithoutChangingFormattingErrors(int limit)
    {
        var output = TestOutputCapture.Create(limit, shared: true);
        ITestOutput writer = output;
        writer.WriteLine("private");
        writer.WriteLine("formatted {0}", "private");
        output.WriteFrameworkLine("retry summary");
        Assert.Throws<FormatException>(() => writer.WriteLine("{1}", 42));
        Assert.Equal(string.Empty, output.GetOutput());
    }

    [Test]
    public void ConcurrentWriters_ShareOneBudgetAndMarker()
    {
        var line = "line" + _newline;
        var output = TestOutputCapture.Create(16 * line.Length);
        Parallel.For(0, 512, _ => output.WriteLine("line"));
        var expected = string.Concat(Enumerable.Repeat(line, 16));
        Assert.Equal($"{expected}{Marker}{_newline}", output.GetOutput());
    }

    [Test]
    [NotInParallel]
    public async Task Run_ValidatesTheLimitBeforeEnumerationAndReleasesTheEngineAsync()
    {
        var engine = new TestExecutionEngine();
        var sink = new RecordingSink();
        var enumerated = false;
        IEnumerable<TestCaseDescriptor> Selection()
        {
            enumerated = true;
            yield return TestCaseDescriptorBuilder.For<object>("test").Build();
        }

        foreach (var value in new[] { "-1", "+4", " 1", "1.5", "2147483648", "invalid-value" })
        {
            using var invalid = EnvironmentVariableGuard.Set(Variable, value);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => engine.RunAsync(Selection(), sink, default));
            Assert.Contains(Variable, error.Message);
            Assert.False(error.Message.Contains(value, StringComparison.Ordinal));
        }

        Assert.False(enumerated);
        using var cleared = EnvironmentVariableGuard.Set(Variable, null);
        await engine.RunAsync(Selection(), sink, default);
        Assert.Single(sink.Passed);
    }

    [Test]
    [NotInParallel]
    public async Task Retry_UsesFreshBudgetsFromOneRunSnapshotAndRetainsTheSummaryAsync()
    {
        using var limit = EnvironmentVariableGuard.Set(Variable, "3");
        var attempts = 0;
        var test = TestCaseDescriptorBuilder.For<object>("retry")
            .WithRetry(2, delayMs: 0)
            .WithMethod((_, _) =>
            {
                Environment.SetEnvironmentVariable(Variable, "0");
                TestContext.Current!.Output.WriteLine(++attempts == 1 ? "discard" : "final");
                throw new InvalidOperationException("retry");
            }).Build();
        var engine = new TestExecutionEngine();
        var sink = new RecordingSink();
        await engine.RunAsync([test], sink, default);
        var summary = $"[NextUnit] Test failed after 2 of 2 attempts.{_newline}";
        Assert.Equal($"fin{_newline}{Marker}{_newline}{summary}", Assert.Single(sink.Reports).Output);

        sink = new RecordingSink();
        await engine.RunAsync([test], sink, default);
        Assert.Equal(summary, Assert.Single(sink.Reports).Output);
        Assert.Equal(4, attempts);
    }
}
