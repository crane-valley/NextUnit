using System.Reflection;
using System.Text.Json;
using Microsoft.Testing.Extensions.TrxReport.Abstractions;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.TestHost;
using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

// CI also runs these tests in a fresh process with shared diagnostics enabled.
[NotInParallel(FilterEnvironmentConstraint.Key)]
public sealed class SharedResultTests
{
    private const string Uid = "Cases.Check[0]";
    private static bool Shared => Environment.GetEnvironmentVariable("NEXTUNIT_SHARED_DIAGNOSTICS") == "1";

    private static TestCaseDescriptor Case(string? group = null) => new()
    {
        Id = new TestCaseId(Uid),
        TestClass = typeof(SharedResultTests),
        MethodName = "Check",
        DisplayName = "private display",
        Categories = ["private category"],
        Tags = ["private tag"],
        SkipReason = "private skip",
        MethodMetadata = new TestMethodMetadata { FilePath = "private.cs", LineNumber = 23 },
        TestMethodWithArguments = static (_, _, _) => Task.CompletedTask,
        Arguments = ["private input"],
        DeferredGroupUid = group
    };

    private static TestResultDetails Details => new("private output",
        [new Artifact { FilePath = typeof(SharedResultTests).Assembly.Location, Description = "private attachment" }],
        DateTimeOffset.UnixEpoch, TimeSpan.FromMilliseconds(12));

    [Test]
    public void SharedResult_StoresOnlyPublicIdentityOutcomeAndTiming()
    {
        // Check fields as well as observable values to catch accidental primary constructor captures.
        const BindingFlags fields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        Assert.Equal(3, typeof(TestIdentity).GetFields(fields).Length);
        Assert.Equal(5, typeof(SharedTestResult).GetFields(fields).Length);

        var result = new SharedTestResult(Case("Cases.Check"), TestOutcome.Error, Details);
        Assert.Equal(Uid, result.Identity.Uid);
        Assert.Equal("Cases.Check", result.Identity.DeferredGroupUid);
        Assert.Equal(SelectionKind.DeferredGroup, result.Identity.Classification);
        Assert.Equal(TestOutcome.Error, result.Outcome);
        Assert.Equal(Details.StartTime, result.StartTime);
        Assert.Equal(Details.Duration, result.Duration);
        Assert.Equal(Details.WasExecuted, result.WasExecuted);
        Assert.False(new SharedTestResult(Case(), TestOutcome.Skipped, default).WasExecuted);
        Assert.Null(result.ClassName);
        Assert.Equal(DiagnosticPolicy.Omitted, result.Reason);
    }

    [Test]
    public void SharedResult_DiscoveryKeepsTheMethodIdentifier()
    {
        var node = TestNodeFactory.CreateForDiscovery(Case(), includeTrx: true, includeLocation: true);
        Assert.Equal(Uid, node.Uid.Value);
        Assert.Equal(Shared ? Uid : "private display", node.DisplayName);
        Assert.Equal("Check", Assert.Single(node.Properties.OfType<TestMethodIdentifierProperty>()).MethodName);
        Assert.Single(node.Properties.OfType<TrxFullyQualifiedTypeNameProperty>());
        Assert.Equal(!Shared, node.Properties.OfType<TestFileLocationProperty>().Any());
        Assert.Equal(!Shared, node.Properties.OfType<TestMetadataProperty>().Any());
        Assert.Equal(!Shared, node.Properties.OfType<TrxCategoriesProperty>().Any());
        if (Shared)
        {
            Assert.Equal(3, node.Properties.Count);
            Assert.True(node.Properties.AsEnumerable().All(property => property is DiscoveredTestNodeStateProperty
                or TestMethodIdentifierProperty or TrxFullyQualifiedTypeNameProperty));
        }
    }

    [Test]
    public async Task SharedResult_ProjectsBeforePublishingToTheHostAsync()
    {
        var bus = new RecordingMessageBus();
        using var framework = FilterEnvironmentConstraint.CreateFramework();
        var sink = new NextUnitFramework.MessageBusSink(bus, new SessionUid("test"), framework, includeTrx: true);
        var test = Case();
        var error = new ObservedException("private error", new FormatException("private inner"));
        var details = Details;
        await sink.ReportPassedAsync(test, details);
        await sink.ReportSkippedAsync(test, details);
        await sink.ReportFailedAsync(test, new AssertionFailedException("private failure"), details);
        await sink.ReportErrorAsync(Case("Cases.Check"), error, details);

        var nodes = bus.TestNodeUpdates.Select(update => update.TestNode).ToArray();
        Assert.Equal(4, nodes.Length);
        Assert.Equal(!Shared, error.Read);
        foreach (var node in nodes)
        {
            Assert.Equal(Uid, node.Uid.Value);
            Assert.Equal(Shared ? Uid : "private display", node.DisplayName);
            Assert.True(node.Properties.FirstOrDefault<IProperty>() is TestNodeStateProperty);
            Assert.Single(node.Properties.OfType<TimingProperty>());
            Assert.Single(node.Properties.OfType<TrxFullyQualifiedTypeNameProperty>());
            Assert.Equal(!Shared, node.Properties.OfType<TestMetadataProperty>().Any());
            Assert.Equal(!Shared, node.Properties.OfType<StandardOutputProperty>().Any());
            Assert.Equal(!Shared, node.Properties.OfType<FileArtifactProperty>().Any());
            Assert.Equal(!Shared, node.Properties.OfType<TrxMessagesProperty>().Any());
            Assert.Equal(!Shared, node.Properties.OfType<TrxCategoriesProperty>().Any());
            if (Shared)
            {
                Assert.True(node.Properties.AsEnumerable().All(property =>
                    property is TestNodeStateProperty or TimingProperty or TrxFullyQualifiedTypeNameProperty or TrxExceptionProperty));
            }
        }

        Assert.Single(nodes[0].Properties.OfType<PassedTestNodeStateProperty>());
        Assert.Empty(nodes[0].Properties.OfType<TrxExceptionProperty>());
        Assert.Empty(nodes[1].Properties.OfType<TrxExceptionProperty>());
        var skip = Assert.Single(nodes[1].Properties.OfType<SkippedTestNodeStateProperty>());
        Assert.Equal(Shared ? DiagnosticPolicy.Omitted : "private skip", skip.Explanation);
        var failure = Assert.Single(nodes[2].Properties.OfType<FailedTestNodeStateProperty>());
        Assert.Contains(TestSelection.PositionAdvice, failure.Explanation!);
        var trxFailure = Assert.Single(nodes[2].Properties.OfType<TrxExceptionProperty>());
        Assert.Equal(Shared ? DiagnosticPolicy.Omitted : "private failure", trxFailure.Message);
        var reported = Assert.Single(nodes[3].Properties.OfType<ErrorTestNodeStateProperty>());
        Assert.Contains("Deferred group UID (all rows): Cases.Check", reported.Explanation!);
        var trx = Assert.Single(nodes[3].Properties.OfType<TrxExceptionProperty>());
        Assert.Equal(Shared ? DiagnosticPolicy.Omitted : "private error", trx.Message);
        if (Shared)
        {
            Assert.Equal(string.Empty, trx.StackTrace);
            Assert.Equal(string.Empty, trxFailure.StackTrace);
            Assert.Equal(DiagnosticPolicy.Omitted, reported.Exception!.Message);
            Assert.Null(reported.Exception.InnerException);
            Assert.Equal(DiagnosticPolicy.Omitted, failure.Exception!.Message);
            Assert.False(ReferenceEquals(failure.Exception, reported.Exception));
        }
        else
        {
            Assert.Same(error, reported.Exception);
            Assert.Equal("private failure", failure.Exception!.Message);
        }
    }

    [Test]
    public async Task SharedResult_ReportKeepsReplayInformationWithoutLocalDiagnosticsAsync()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var json = Path.Combine(directory.FullName, "results.json");
            var html = Path.Combine(directory.FullName, "results.html");
            var report = new TestRunReport(json, html);
            await report.ObserveAsync(() => Task.CompletedTask, CancellationToken.None);
            report.Record(new SharedTestResult(Case("Cases.Check"), TestOutcome.Failed, Details));
            report.Complete(sessionFailed: false);

            using var doc = JsonDocument.Parse(File.ReadAllBytes(json));
            var failure = doc.RootElement.GetProperty("failures")[0];
            Assert.Equal(Uid, failure.GetProperty("resultUid").GetString());
            Assert.Equal("Cases.Check", failure.GetProperty("uid").GetString());
            Assert.Equal("deferredGroup", failure.GetProperty("selection").GetString());
            Assert.Equal(DiagnosticPolicy.Omitted, failure.GetProperty("message").GetString());
            Assert.Equal(JsonValueKind.Null, failure.GetProperty("exceptionType").ValueKind);
            Assert.False(failure.TryGetProperty("location", out _));
            Assert.Contains("Cases.Check", File.ReadAllText(html));
            Assert.DoesNotContainSubstring("private", File.ReadAllText(html));
            Assert.DoesNotContainSubstring("private", File.ReadAllText(json));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private sealed class ObservedException : Exception
    {
        public ObservedException() { }
        public ObservedException(string message) : base(message) { }
        public ObservedException(string message, Exception innerException) : base(message, innerException) { }

        public bool Read { get; private set; }

        public override string Message
        {
            get
            {
                Read = true;
                return base.Message;
            }
        }
    }
}
