using System.Reflection;
using Microsoft.VisualStudio.TestPlatform.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Adapter;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Logging;
using NextUnit.Internal;
using Xunit;
using VsOutcome = Microsoft.VisualStudio.TestPlatform.ObjectModel.TestOutcome;

namespace NextUnit.TestAdapter.Tests;

// CI also runs this class in its own process with shared diagnostics enabled.
[Collection("ExecutorFiltering")]
public sealed class AdapterDiagnosticsTests : IDisposable
{
    private static string Source => typeof(AdapterDiagnosticsTests).Assembly.Location;
    private static bool Shared => Environment.GetEnvironmentVariable("NEXTUNIT_SHARED_DIAGNOSTICS") == "1";

    public void Dispose() => Generated.GeneratedTestRegistry.Clear();

    [Fact]
    public void Filter_SeesPublicCaseAndCanMatchOriginalValues()
    {
        Generated.GeneratedTestRegistry.Reset(includeSecondProvider: false, typedRow: true);
        var context = DispatchProxy.Create<IRunContext, InvestigationRunContext>();
        var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
        static void CheckRow(TestCase row)
        {
            Assert.Equal(Shared ? row.FullyQualifiedName : "row-only display name", row.DisplayName);
            if (Shared)
            {
                Assert.Empty(row.Traits);
                return;
            }

            Xunit.Assert.Contains(row.Traits, trait => trait.Name == "Category" && trait.Value == "RowCategory");
            Xunit.Assert.Contains(row.Traits, trait => trait.Name == "Tag" && trait.Value == "RowTag");
        }

        var matched = false;
        ((InvestigationRunContext)context).Matcher = (test, values) =>
        {
            if (values("Category") is string[] categories && categories.Contains("RowCategory") &&
                values("Tag") is string[] tags && tags.Contains("RowTag"))
            {
                CheckRow(test);
                // Structural diagnostics never evaluate the typed row's private display name.
                Assert.Equal(test.DisplayName, values("DisplayName") as string);
                matched = true;
                return true;
            }

            return false;
        };

        new NextUnitTestExecutor().RunTests(new[] { Source }, context, handle);

        Assert.True(matched);
        var result = Assert.Single(((InvestigationFrameworkHandle)handle).Results);
        Assert.Equal(VsOutcome.Passed, result.Outcome);
        CheckRow(result.TestCase);
    }

    [Fact]
    public void Filter_MatchesVSTestTraitSemanticsWithoutPublishingTheCriteria()
    {
        var descriptor = new TestCaseDescriptor
        {
            Id = new TestCaseId("Cases.Filter"),
            DisplayName = "private name",
            Categories = ["one", "one", "ONE", "two"],
            Tags = ["tag", "one"],
            SkipReason = "private skip",
            IsExplicit = true,
            ExplicitReason = "private reason"
        };
        var filter = DispatchProxy.Create<ITestCaseFilterExpression, InvestigationRejectAllFilter>();
        ((InvestigationRejectAllFilter)filter).Matcher = (test, value) =>
        {
            Assert.Equal(Shared ? descriptor.Id.Value : descriptor.DisplayName, test.DisplayName);
            Assert.Equal(!Shared, test.Traits.Any());
            Assert.Equal(descriptor.Id.Value, value("fullyQualifiedName") as string);
            Assert.Equal(descriptor.DisplayName, value("displayName") as string);
            Assert.Null(value("unrelated"));
            Assert.Equal(new[] { "one", "one", "ONE", "two" }, value("CATEGORY") as string[]);
            Assert.Equal(new[] { "tag", "one" }, value("tag") as string[]);
            Assert.Equal(new[] { "private skip" }, value("SkipReason") as string[]);
            Assert.Equal(new[] { "true" }, value("Explicit") as string[]);
            Assert.Equal(new[] { "private reason" }, value("ExplicitReason") as string[]);
            var tags = (string[])value("Tag")!;
            tags[0] = "changed";
            Assert.Equal("tag", ((string[])value("Tag")!)[0]);
            return true;
        };

        Assert.True(VSTestCaseFactory.Matches(descriptor, Source, filter));
    }

    [Fact]
    public void Filter_EmptyDisplayNameAndAbsentTraitsUseHostDefaults()
    {
        var descriptor = new TestCaseDescriptor { Id = new TestCaseId("Cases.Bare"), DisplayName = "" };
        var filter = DispatchProxy.Create<ITestCaseFilterExpression, InvestigationRejectAllFilter>();
        ((InvestigationRejectAllFilter)filter).Matcher = (_, value) =>
        {
            Assert.Equal(descriptor.Id.Value, value("DisplayName") as string);
            Assert.Null(value("Tag"));
            Assert.Null(value("Category"));
            Assert.Null(value("SkipReason"));
            Assert.Null(value("Explicit"));
            return true;
        };
        Assert.True(VSTestCaseFactory.Matches(descriptor, Source, filter));
    }

    [Fact]
    public async Task Results_KeepTimingAndIdentityAndRestrictPrivateDetailsAsync()
    {
        var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
        var sink = new NextUnitTestExecutor.VSTestResultSink(handle, Source);
        var descriptor = new TestCaseDescriptor
        {
            Id = new TestCaseId("Cases.Value"),
            DisplayName = "private name",
            Categories = ["private category"],
            SkipReason = "private reason"
        };
        var details = new TestResultDetails("private output",
            [new Artifact { FilePath = Source }, new Artifact { FilePath = Source + ".missing" }],
            DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(12));

        await sink.ReportPassedAsync(descriptor, details);
        await sink.ReportSkippedAsync(descriptor, details);
        await sink.ReportFailedAsync(descriptor, new AssertionFailedException("private failure"), details);
        var results = ((InvestigationFrameworkHandle)handle).Results;
        Assert.Equal(3, results.Count);
        foreach (var result in results)
        {
            Assert.Equal(descriptor.Id.Value, result.TestCase.FullyQualifiedName);
            Assert.Equal(Shared ? descriptor.Id.Value : descriptor.DisplayName, result.TestCase.DisplayName);
            Assert.Equal(Source, result.TestCase.Source);
            Assert.Equal(!Shared, result.TestCase.Traits.Any());
            Assert.Equal(details.StartTime, result.StartTime);
            Assert.Equal(details.EndTime, result.EndTime);
            Assert.Equal(details.Duration, result.Duration);
            Assert.Equal(Shared ? 0 : 2, result.Messages.Count);
            Assert.Equal(Shared ? 0 : 1, result.Attachments.Count);
        }
        Assert.Null(Assert.Single(results.Where(r => r.Outcome == VsOutcome.Passed)).ErrorMessage);
        Assert.Equal(Shared ? DiagnosticPolicy.Omitted : "private reason",
            Assert.Single(results.Where(r => r.Outcome == VsOutcome.Skipped)).ErrorMessage);
        Assert.Equal(Shared ? DiagnosticPolicy.Omitted : "private failure",
            Assert.Single(results.Where(r => r.Outcome == VsOutcome.Failed)).ErrorMessage);
    }

    [Fact]
    public async Task Errors_OmitTheOriginalExceptionAndItsStackOnlyInSharedModeAsync()
    {
        var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
        var sink = new NextUnitTestExecutor.VSTestResultSink(handle, Source);
        var error = new InvalidOperationException("private error", new FormatException("private inner"));
        await sink.ReportErrorAsync(new TestCaseDescriptor { Id = new TestCaseId("Cases.Error") }, error);

        var result = Assert.Single(((InvestigationFrameworkHandle)handle).Results);
        Assert.Equal(VsOutcome.Failed, result.Outcome);
        Assert.Equal(Shared ? DiagnosticPolicy.Omitted : error.Message, result.ErrorMessage);
        if (Shared)
        {
            Assert.Null(result.ErrorStackTrace);
        }
        else
        {
            Assert.Contains("private inner", result.ErrorStackTrace!);
        }
    }

    [Fact]
    public void MissingAssembly_ReportsFailureAndPreservesSelection()
    {
        var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
        var selected = new TestCase("Group.Case", new Uri(NextUnitTestExecutor.ExecutorUri), Source + ".missing")
        {
            DisplayName = "private name"
        };
        selected.Traits.Add("Tag", "private tag");
        new NextUnitTestExecutor().RunTests(new[] { selected }, null, handle);

        var record = (InvestigationFrameworkHandle)handle;
        var result = Assert.Single(record.Results);
        Assert.Equal(VsOutcome.Failed, result.Outcome);
        Assert.Equal(selected.Id, result.TestCase.Id);
        Assert.Equal(Shared ? selected.FullyQualifiedName : selected.DisplayName, result.TestCase.DisplayName);
        Assert.Equal(Shared, !result.TestCase.Traits.Any());
        Assert.Null(result.ErrorStackTrace);
        Assert.Empty(result.Messages);
        Assert.Equal(2, record.Messages.Count);
        var error = Assert.Single(record.Messages.Where(m => m.Level == TestMessageLevel.Error));
        var warning = Assert.Single(record.Messages.Where(m => m.Level == TestMessageLevel.Warning));
        Assert.Equal(error.Message, result.ErrorMessage);
        Assert.Contains("Cannot load the registry", error.Message);
        Assert.Contains("Could not load assembly", warning.Message);
        Assert.Equal(Shared, warning.Message.Contains(DiagnosticPolicy.Omitted));
        Assert.All(record.Messages, entry =>
        {
            Assert.Equal(!Shared, entry.Message.Contains(selected.Source));
            Assert.DoesNotContainSubstring("private name", entry.Message);
            Assert.DoesNotContainSubstring("private tag", entry.Message);
        });
    }

    [Fact]
    public void MissingSelection_ReportsTheError()
    {
        Generated.GeneratedTestRegistry.Reset(includeSecondProvider: false);
        var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
        var selected = new TestCase("Unknown.Row", new Uri(NextUnitTestExecutor.ExecutorUri), Source);
        new NextUnitTestExecutor().RunTests(new[] { selected }, null, handle);

        var record = (InvestigationFrameworkHandle)handle;
        Assert.Empty(record.Results);
        var error = Assert.Single(record.Messages);
        Assert.Equal(TestMessageLevel.Error, error.Level);
        Assert.Contains("was not found", error.Message);
        Assert.Contains("Refresh test discovery.", error.Message);
        Assert.Equal(!Shared, error.Message.Contains(selected.FullyQualifiedName));
        Assert.Equal(!Shared, error.Message.Contains(Source));
    }

    [Fact]
    public void SourceAndDisposalFailures_KeepTheOperation()
    {
        var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
        var error = new InvalidOperationException("private diagnostic");
        AdapterDiagnostics.ReportSourceFailure(handle, "discovering tests", Source, error);
        AdapterDiagnostics.ReportSharedInstanceDisposalFailure(handle, error);

        var messages = ((InvestigationFrameworkHandle)handle).Messages;
        Assert.Equal(2, messages.Count);
        var discovery = Assert.Single(messages.Where(entry => entry.Message.Contains("discovering tests")));
        Assert.Equal(!Shared, discovery.Message.Contains(Source));
        Xunit.Assert.Contains(messages, entry => entry.Message.Contains("disposing shared data"));
        Assert.All(messages, entry =>
        {
            Assert.Equal(TestMessageLevel.Error, entry.Level);
            Assert.Equal(!Shared, entry.Message.Contains(error.Message));
            Assert.Equal(!Shared, entry.Message.Contains(nameof(InvalidOperationException)));
            Assert.Equal(Shared, entry.Message.Contains(DiagnosticPolicy.Omitted));
        });
    }
}
