using BenchmarkSupport;
using NextUnit;

namespace SpeedComparison.Analysis.Tests;

public class TestRunSummaryTests
{
    [Test]
    public void OnlyExactFinalResultsAreAccepted()
    {
        const string valid = "Test run summary: Passed! - demo\n  total: 127\n  failed: 0\n  succeeded: 127\n  skipped: 0\n  duration: 123ms";
        TestRunSummary.Verify(valid, 127);
        TestRunSummary.Verify(valid.Replace("\n", "\r\n"), 127);
        var skipped = valid.Replace("succeeded: 127", "succeeded: 126").Replace("skipped: 0", "skipped: 1");
        TestRunSummary.Verify(skipped, 127, 1);
        foreach (var output in new[]
        {
            "total: 127", valid.Replace("127", "1270"), skipped, valid.Replace("failed: 0", "failed: 1"),
            valid + "\nTest run summary: Failed!", valid.Replace("succeeded: 127", "succeeded: 126")
        })
        {
            Assert.Throws<InvalidOperationException>(() => TestRunSummary.Verify(output, 127));
        }
    }
}
