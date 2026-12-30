using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.TestPlatform.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Adapter;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Logging;
using NextUnit.Internal;
using Xunit;
using TestResult = Microsoft.VisualStudio.TestPlatform.ObjectModel.TestResult;
using VsOutcome = Microsoft.VisualStudio.TestPlatform.ObjectModel.TestOutcome;

namespace NextUnit.TestAdapter.Tests
{
    [CollectionDefinition("ExecutorFiltering", DisableParallelization = true)]
    public sealed class ExecutorFilteringCollection
    {
    }

    [Collection("ExecutorFiltering")]
    public sealed class NextUnitTestExecutorFilteringTests : IDisposable
    {
        private static string Source => typeof(NextUnitTestExecutorFilteringTests).Assembly.Location;

        public void Dispose() => Generated.GeneratedTestRegistry.Clear();

        [Fact]
        public void Selection_StopsGroupingOnCancellation()
        {
            var executor = new NextUnitTestExecutor();
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
            var read = 0;
            IEnumerable<TestCase> Selection()
            {
                for (var i = 0; i < 100; i++)
                {
                    if (++read == 2)
                    {
                        executor.Cancel();
                    }
                    yield return new TestCase("Selected", new Uri(NextUnitTestExecutor.ExecutorUri), Source);
                }
            }
            executor.RunTests(Selection(), null, handle);
            Assert.Equal(2, read);
            Assert.Empty(((InvestigationFrameworkHandle)handle).Results);
        }

        [Fact]
        public async Task SyncEntry_DoesNotCaptureTheBlockedCallerContextAsync()
        {
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
            Generated.GeneratedTestRegistry.ResetAsyncCase();
            var context = new CaptureContext();
            await Task.Run(() =>
            {
                var previous = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(context);
                try
                {
                    new NextUnitTestExecutor().RunTests([Source], null, handle);
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(previous);
                }
            }, TestContext.Current.CancellationToken);
            Assert.False(context.Posted);
            Assert.Equal(VsOutcome.Passed, Assert.Single(((InvestigationFrameworkHandle)handle).Results).Outcome);
        }

        private sealed class CaptureContext : SynchronizationContext
        {
            public bool Posted { get; private set; }

            public override void Post(SendOrPostCallback callback, object? state)
            {
                Posted = true;
                base.Post(callback, state);
            }
        }

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(false, true, false)]
        [InlineData(true, false, false)]
        [InlineData(true, true, false)]
        [InlineData(false, false, true)]
        [InlineData(true, false, true)]
        public async Task CancelKeepsTheTokenAliveThroughLateProviderCleanupAsync(bool deferred, bool stream, bool reference)
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var timeout = TimeSpan.FromSeconds(10);

            async Task FinishAsync(CancellationToken token)
            {
                await resume.Task;
                try
                {
                    completed.TrySetResult(token.WaitHandle.WaitOne(0));
                }
                catch (Exception ex)
                {
                    completed.TrySetException(ex);
                }
            }

            async Task<object[]> RowsAsync(CancellationToken token)
            {
                entered.TrySetResult();
                await FinishAsync(token);
                return [42];
            }

            async IAsyncEnumerable<object?> StreamAsync([EnumeratorCancellation] CancellationToken token)
            {
                try
                {
                    entered.TrySetResult();
                    await Task.Delay(Timeout.Infinite, token);
                    yield return 42;
                }
                finally
                {
                    await FinishAsync(token);
                }
            }

            async ValueTask<TestDataValue<int>?> LoadAsync(string key, string version, CancellationToken token)
            {
                entered.TrySetResult();
                await FinishAsync(token);
                return new(key, version, 42);
            }

            var previous = Generated.GeneratedTestRegistry.TestDataDescriptors;
            Generated.GeneratedTestRegistry.TestDataDescriptors =
            [
                new TestDataDescriptor
                {
                    BaseId = "Investigation.Dynamic",
                    TestClass = typeof(InvestigationTarget),
                    MethodName = "Dynamic",
                    DataSourceName = "FirstRows",
                    DeferredEnumeration = deferred,
                    DataSourceProvider = reference ? () => new[] { new TestDataReference<int>("A", "v1", LoadAsync) } : null,
                    AsyncDataSourceProvider = reference ? null : token => stream
                        ? AsyncDataSourceAdapter.FromAsyncEnumerableAsync(StreamAsync(token), token)
                        : AsyncDataSourceAdapter.FromTaskAsync(RowsAsync(token), token),
                    TestMethodWithArguments = static (_, _, _) => Task.CompletedTask
                }
            ];
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
            var executor = new NextUnitTestExecutor();
            var run = Task.Run(() => executor.RunTests([Source], null, handle), TestContext.Current.CancellationToken);
            try
            {
                await entered.Task.WaitAsync(timeout, TestContext.Current.CancellationToken);
                executor.Cancel();
                await run.WaitAsync(timeout, TestContext.Current.CancellationToken);
                executor.RunTests(Array.Empty<string>(), null, handle);
            }
            finally
            {
                Generated.GeneratedTestRegistry.TestDataDescriptors = previous;
                resume.TrySetResult();
                executor.Cancel();
                await run.WaitAsync(timeout, CancellationToken.None);
            }
            Assert.True(await completed.Task.WaitAsync(timeout, TestContext.Current.CancellationToken));
        }

        [Fact]
        public void Overlap_CannotReplaceTheActiveCancellationSource()
        {
            var executor = new NextUnitTestExecutor();
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
            IEnumerable<string> Sources()
            {
                Assert.Throws<InvalidOperationException>(() => executor.RunTests(Array.Empty<TestCase>(), null, handle));
                executor.Cancel();
                yield return Source;
            }

            executor.RunTests(Sources(), null, handle);
            Assert.Empty(((InvestigationFrameworkHandle)handle).Results);
            executor.RunTests(Array.Empty<string>(), null, handle);
        }

        [Fact]
        public void SourceRun_RejectAllFilterDoesNotRunTestBodies()
        {
            Generated.GeneratedTestRegistry.Reset(includeSecondProvider: false);
            var context = DispatchProxy.Create<IRunContext, InvestigationRunContext>();
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();

            new NextUnitTestExecutor().RunTests(new[] { Source }, context, handle);

            var contextState = (InvestigationRunContext)context;
            var handleState = (InvestigationFrameworkHandle)handle;
            Assert.Equal(1, contextState.FilterRequests);
            Assert.Equal(2, contextState.FilterMatches);
            Assert.Equal(1, Generated.GeneratedTestRegistry.FirstProviderCalls);
            Assert.Equal(0, Generated.GeneratedTestRegistry.OrdinaryBodyCalls);
            Assert.Equal(0, Generated.GeneratedTestRegistry.DynamicBodyCalls);
            Assert.Empty(handleState.Results);
            Assert.Empty(handleState.Messages);
            Assert.Contains("Category", contextState.SupportedProperties);
            Assert.Contains("Tag", contextState.SupportedProperties);
            Assert.Equal("Category", contextState.PropertyResolver!("category")!.Label);
            Assert.Null(contextState.PropertyResolver("UnknownProperty"));
        }

        [Theory]
        [InlineData("FullyQualifiedName")]
        [InlineData("DisplayName")]
        [InlineData("Category")]
        [InlineData("Tag")]
        public void SourceRun_MatchesExpandedRowIdentityAndMetadata(string property)
        {
            Generated.GeneratedTestRegistry.Reset(includeSecondProvider: false, typedRow: true);
            var context = DispatchProxy.Create<IRunContext, InvestigationRunContext>();
            var expected = property switch
            {
                "FullyQualifiedName" => $"Investigation.Dynamic:{typeof(InvestigationTarget).FullName}.FirstRows[0]",
                "DisplayName" => "row-only display name",
                "Category" => "RowCategory",
                _ => "RowTag"
            };
            ((InvestigationRunContext)context).Matcher = (_, values) =>
                values(property) is string value ? value == expected :
                values(property) is string[] labels && labels.Contains(expected);
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();

            new NextUnitTestExecutor().RunTests(new[] { Source }, context, handle);

            Assert.Equal(1, Generated.GeneratedTestRegistry.FirstProviderCalls);
            Assert.Equal(0, Generated.GeneratedTestRegistry.OrdinaryBodyCalls);
            Assert.Equal(1, Generated.GeneratedTestRegistry.DynamicBodyCalls);
            Assert.Equal("row-only display name", Assert.Single(((InvestigationFrameworkHandle)handle).Results).TestCase.DisplayName);
            Assert.Empty(((InvestigationFrameworkHandle)handle).Messages);
        }

        [Fact]
        public void SourceRun_InvalidFilterReportsErrorBeforeProviderOrBodyExecution()
        {
            Generated.GeneratedTestRegistry.Reset(includeSecondProvider: false);
            var context = DispatchProxy.Create<IRunContext, InvestigationRunContext>();
            ((InvestigationRunContext)context).FilterFailure = new TestPlatformFormatException("Unsupported filter property");
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();

            new NextUnitTestExecutor().RunTests(new[] { Source }, context, handle);

            Assert.Equal(0, Generated.GeneratedTestRegistry.FirstProviderCalls);
            Assert.Equal(0, Generated.GeneratedTestRegistry.OrdinaryBodyCalls);
            Assert.Equal(0, Generated.GeneratedTestRegistry.DynamicBodyCalls);
            Assert.Empty(((InvestigationFrameworkHandle)handle).Results);
            var message = Assert.Single(((InvestigationFrameworkHandle)handle).Messages);
            Assert.Equal(TestMessageLevel.Error, message.Level);
            Assert.Contains("Unsupported filter property", message.Message);
        }

        [Fact]
        public void SourceRun_FilterMatchFailureReportsErrorAndDoesNotRunBodies()
        {
            Generated.GeneratedTestRegistry.Reset(includeSecondProvider: false);
            var context = DispatchProxy.Create<IRunContext, InvestigationRunContext>();
            ((InvestigationRunContext)context).Matcher = (_, _) => throw new InvalidOperationException("Filter evaluation failed");
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();

            new NextUnitTestExecutor().RunTests(new[] { Source }, context, handle);

            Assert.Equal(0, Generated.GeneratedTestRegistry.OrdinaryBodyCalls);
            Assert.Equal(0, Generated.GeneratedTestRegistry.DynamicBodyCalls);
            Assert.Empty(((InvestigationFrameworkHandle)handle).Results);
            var message = Assert.Single(((InvestigationFrameworkHandle)handle).Messages);
            Assert.Equal(TestMessageLevel.Error, message.Level);
            Assert.Contains("Filter evaluation failed", message.Message);
        }

        [Fact]
        public void SourceRun_NullContextPreservesUnfilteredExecution()
        {
            Generated.GeneratedTestRegistry.Reset(includeSecondProvider: false);
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();

            new NextUnitTestExecutor().RunTests(new[] { Source }, null, handle);

            Assert.Equal(1, Generated.GeneratedTestRegistry.FirstProviderCalls);
            Assert.Equal(1, Generated.GeneratedTestRegistry.OrdinaryBodyCalls);
            Assert.Equal(1, Generated.GeneratedTestRegistry.DynamicBodyCalls);
            Assert.Equal(2, ((InvestigationFrameworkHandle)handle).Results.Count);
            Assert.Empty(((InvestigationFrameworkHandle)handle).Messages);
        }

        [Fact]
        public void FilterProperties_DoNotAdvertiseExplicitOptIn()
        {
            Xunit.Assert.DoesNotContain("Explicit", VSTestCaseFactory.SupportedFilterProperties);
            Xunit.Assert.DoesNotContain("ExplicitReason", VSTestCaseFactory.SupportedFilterProperties);
            Assert.Null(VSTestCaseFactory.GetFilterProperty("Explicit"));
            Assert.Null(VSTestCaseFactory.GetFilterProperty("explicitreason"));
        }

        [Fact]
        public void SourceRun_ExcludesExplicitCasesBeforeProviderExecution()
        {
            Generated.GeneratedTestRegistry.Reset(includeSecondProvider: false, explicitTests: true);
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();

            new NextUnitTestExecutor().RunTests(new[] { Source }, null, handle);

            Assert.Equal(0, Generated.GeneratedTestRegistry.FirstProviderCalls);
            Assert.Equal(0, Generated.GeneratedTestRegistry.OrdinaryBodyCalls);
            Assert.Equal(0, Generated.GeneratedTestRegistry.DynamicBodyCalls);
            Assert.Empty(((InvestigationFrameworkHandle)handle).Results);
            Assert.Empty(((InvestigationFrameworkHandle)handle).Messages);
        }

        [Fact]
        public void SelectedExplicitCase_PreservesExplicitSelectionOptIn()
        {
            Generated.GeneratedTestRegistry.Reset(includeSecondProvider: false, explicitTests: true);
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
            var selected = new TestCase("Investigation.Ordinary", new Uri(NextUnitTestExecutor.ExecutorUri), Source);

            new NextUnitTestExecutor().RunTests(new[] { selected }, null, handle);

            Assert.Equal(0, Generated.GeneratedTestRegistry.FirstProviderCalls);
            Assert.Equal(1, Generated.GeneratedTestRegistry.OrdinaryBodyCalls);
            Assert.Equal(0, Generated.GeneratedTestRegistry.DynamicBodyCalls);
            Assert.Equal(VsOutcome.Passed, Assert.Single(((InvestigationFrameworkHandle)handle).Results).Outcome);
            Assert.Empty(((InvestigationFrameworkHandle)handle).Messages);
        }

        [Fact]
        public void SourceRun_ExcludedPrerequisiteReportsMissingDependencyWithoutRunningBodies()
        {
            Generated.GeneratedTestRegistry.ResetDependencyCases();
            var context = DispatchProxy.Create<IRunContext, InvestigationRunContext>();
            ((InvestigationRunContext)context).Matcher = (_, values) =>
                values("FullyQualifiedName") is string id && id != "Investigation.Prerequisite";
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();

            new NextUnitTestExecutor().RunTests(new[] { Source }, context, handle);

            Assert.Empty(Generated.GeneratedTestRegistry.DependencyExecutions);
            Assert.Empty(((InvestigationFrameworkHandle)handle).Results);
            var message = Assert.Single(((InvestigationFrameworkHandle)handle).Messages);
            Assert.Equal(TestMessageLevel.Error, message.Level);
            Assert.Contains("Missing dependency Investigation.Prerequisite for Dependent", message.Message);
        }

        [Fact]
        public void SourceRun_CompleteDependencySelectionRunsPrerequisiteBeforeDependent()
        {
            Generated.GeneratedTestRegistry.ResetDependencyCases();
            var context = DispatchProxy.Create<IRunContext, InvestigationRunContext>();
            ((InvestigationRunContext)context).Matcher = (_, _) => true;
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();

            new NextUnitTestExecutor().RunTests(new[] { Source }, context, handle);

            var executionOrder = Generated.GeneratedTestRegistry.DependencyExecutions.ToList();
            Assert.Equal(3, executionOrder.Count);
            Assert.Contains("Prerequisite", executionOrder);
            Assert.Contains("Dependent", executionOrder);
            Assert.Contains("Independent", executionOrder);
            Assert.True(executionOrder.IndexOf("Prerequisite") < executionOrder.IndexOf("Dependent"));
            var results = ((InvestigationFrameworkHandle)handle).Results;
            Assert.Equal(3, results.Count);
            Xunit.Assert.All(results, result => Assert.Equal(VsOutcome.Passed, result.Outcome));
            Assert.Empty(((InvestigationFrameworkHandle)handle).Messages);
        }

        [Fact]
        public void SelectedCases_MissingPrerequisitePreservesSameFailClosedPolicy()
        {
            Generated.GeneratedTestRegistry.ResetDependencyCases();
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
            var selected = new[] { "Investigation.Dependent", "Investigation.Independent" }
                .Select(id => new TestCase(id, new Uri(NextUnitTestExecutor.ExecutorUri), Source));

            new NextUnitTestExecutor().RunTests(selected, null, handle);

            Assert.Empty(Generated.GeneratedTestRegistry.DependencyExecutions);
            Assert.Empty(((InvestigationFrameworkHandle)handle).Results);
            var message = Assert.Single(((InvestigationFrameworkHandle)handle).Messages);
            Assert.Equal(TestMessageLevel.Error, message.Level);
            Assert.Contains("Missing dependency Investigation.Prerequisite for Dependent", message.Message);
        }

        [Fact]
        public void SelectedDifferentMethod_DoesNotExpandUnselectedProvider()
        {
            Generated.GeneratedTestRegistry.Reset(includeSecondProvider: false);
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
            var selected = new TestCase("Investigation.Ordinary", new Uri(NextUnitTestExecutor.ExecutorUri), Source);

            new NextUnitTestExecutor().RunTests(new[] { selected }, null, handle);

            Assert.Equal(0, Generated.GeneratedTestRegistry.FirstProviderCalls);
            Assert.Equal(1, Generated.GeneratedTestRegistry.OrdinaryBodyCalls);
            Assert.Equal(0, Generated.GeneratedTestRegistry.DynamicBodyCalls);
            Assert.Equal(VsOutcome.Passed, Assert.Single(((InvestigationFrameworkHandle)handle).Results).Outcome);
        }

        [Fact]
        public void SelectedRow_DoesNotExpandUnselectedProviderOfSameMethod()
        {
            Generated.GeneratedTestRegistry.Reset(includeSecondProvider: true);
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
            var rowId = $"Investigation.Dynamic:{typeof(InvestigationTarget).FullName}.FirstRows[0]";
            var selected = new TestCase(rowId, new Uri(NextUnitTestExecutor.ExecutorUri), Source);

            new NextUnitTestExecutor().RunTests(new[] { selected }, null, handle);

            Assert.Equal(1, Generated.GeneratedTestRegistry.FirstProviderCalls);
            Assert.Equal(0, Generated.GeneratedTestRegistry.SecondProviderCalls);
            Assert.Equal(0, Generated.GeneratedTestRegistry.OrdinaryBodyCalls);
            Assert.Equal(1, Generated.GeneratedTestRegistry.DynamicBodyCalls);
            Assert.Equal(VsOutcome.Passed, Assert.Single(((InvestigationFrameworkHandle)handle).Results).Outcome);
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void SelectedDeferredOrRepeatedRow_PreservesSourceSelection(bool deferred, bool repeated)
        {
            Generated.GeneratedTestRegistry.Reset(includeSecondProvider: true, deferred: deferred, repeated: repeated);
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
            var groupId = $"Investigation.Dynamic:{typeof(InvestigationTarget).FullName}.FirstRows";
            var selectedId = deferred && !repeated ? groupId : $"{groupId}[0]{(repeated ? "#1" : "")}";
            var selected = new TestCase(selectedId, new Uri(NextUnitTestExecutor.ExecutorUri), Source);

            new NextUnitTestExecutor().RunTests(new[] { selected }, null, handle);

            Assert.Equal(1, Generated.GeneratedTestRegistry.FirstProviderCalls);
            Assert.Equal(0, Generated.GeneratedTestRegistry.SecondProviderCalls);
            string[] expectedIds = (deferred, repeated) switch
            {
                (true, true) => [$"{groupId}[0]#0", $"{groupId}[0]#1"],
                (true, false) => [$"{groupId}[0]"],
                _ => [$"{groupId}[0]#1"]
            };
            var results = ((InvestigationFrameworkHandle)handle).Results;
            Assert.Equal(expectedIds.Length, Generated.GeneratedTestRegistry.DynamicBodyCalls);
            Xunit.Assert.Equal(expectedIds, results.Select(result => result.TestCase.FullyQualifiedName).Order(StringComparer.Ordinal));
            Assert.All(results, result => Assert.Equal(VsOutcome.Passed, result.Outcome));
            Assert.Empty(((InvestigationFrameworkHandle)handle).Messages);
        }

        [Fact]
        public void MissingSelectedRegistryIsAnError()
        {
            foreach (var path in new[] { Source + ".missing", typeof(NextUnit.Assert).Assembly.Location })
            {
                var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
                var selected = new TestCase("Missing", new Uri(NextUnitTestExecutor.ExecutorUri), path);
                new NextUnitTestExecutor().RunTests(new[] { selected }, null, handle);
                var recorded = (InvestigationFrameworkHandle)handle;
                Xunit.Assert.Contains(recorded.Messages, item => item.Level == TestMessageLevel.Error && item.Message.Contains(path));
                Assert.Equal(VsOutcome.Failed, Assert.Single(recorded.Results).Outcome);
            }
        }

        [Fact]
        public void FailuresKeepInnerDetailsAndDoNotStopLaterResults()
        {
            Generated.GeneratedTestRegistry.ResetOutcomeCases(Source, new BrokenMessage());
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
            new NextUnitTestExecutor().RunTests(new[] { Source }, null, handle);
            var results = ((InvestigationFrameworkHandle)handle).Results.ToDictionary(result => result.TestCase.FullyQualifiedName);
            Assert.Equal(5, results.Count);
            Assert.Contains(nameof(BrokenMessage), results["Investigation.Error"].ErrorMessage);
            Assert.Contains("inner detail", results["Investigation.Assertion"].ErrorStackTrace);
        }

        private sealed class BrokenMessage : Exception
        {
            public BrokenMessage() { }
            public BrokenMessage(string message) : base(message) { }
            public BrokenMessage(string message, Exception innerException) : base(message, innerException) { }

            public override string Message => throw new FormatException();
        }

        [Fact]
        public void AttachmentsRetainLiteralFileNamesAndExtendedWindowsPaths()
        {
            var path = Path.GetFullPath(Path.Combine(Path.GetTempPath(), $"trace #{Guid.NewGuid():N}%20.txt"));
            File.WriteAllText(path, "test");
            try
            {
                var input = OperatingSystem.IsWindows() && !path.StartsWith(@"\\", StringComparison.Ordinal)
                    ? @"\\?\" + path
                    : path;
                Generated.GeneratedTestRegistry.ResetOutcomeCases(input);
                var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
                new NextUnitTestExecutor().RunTests([Source], null, handle);
                var output = Assert.Single(((InvestigationFrameworkHandle)handle).Results
                    .Where(result => result.TestCase.FullyQualifiedName == "Investigation.Output"));
                var attachment = Assert.Single(Assert.Single(output.Attachments).Attachments);
                Assert.Equal(path, attachment.Uri.LocalPath);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Theory]
        [InlineData(null)]
        [InlineData("4")]
        [InlineData("0")]
        public void RunTests_ReportsFailuresSkipsOutputAndAttachments(string? limit)
        {
            Generated.GeneratedTestRegistry.ResetOutcomeCases(Path.GetRelativePath(Environment.CurrentDirectory, Source));
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();

            const string variable = "NEXTUNIT_MAX_OUTPUT_CHARS";
            var previous = Environment.GetEnvironmentVariable(variable);
            try
            {
                Environment.SetEnvironmentVariable(variable, limit);
                new NextUnitTestExecutor().RunTests(new[] { Source }, null, handle);
            }
            finally
            {
                Environment.SetEnvironmentVariable(variable, previous);
            }

            var results = ((InvestigationFrameworkHandle)handle).Results.ToDictionary(result => result.TestCase.FullyQualifiedName);
            Assert.Equal(5, results.Count);
            var failure = results["Investigation.Assertion"];
            Assert.Equal(VsOutcome.Failed, failure.Outcome);
            Assert.Contains("assertion failed", failure.ErrorMessage);
            Assert.False(string.IsNullOrWhiteSpace(failure.ErrorStackTrace));

            var error = results["Investigation.Error"];
            Assert.Equal(VsOutcome.Failed, error.Outcome);
            Assert.Equal("unexpected error", error.ErrorMessage);
            Assert.False(string.IsNullOrWhiteSpace(error.ErrorStackTrace));

            var skipped = results["Investigation.Skip"];
            Assert.Equal(VsOutcome.Skipped, skipped.Outcome);
            Assert.Equal("disabled", skipped.ErrorMessage);

            var runtimeSkip = results["Investigation.RuntimeSkip"];
            Assert.Equal(VsOutcome.Skipped, runtimeSkip.Outcome);
            Assert.Equal("offline", runtimeSkip.ErrorMessage);
            VerifyOutput(runtimeSkip.Messages.Where(m => m.Category == TestResultMessage.StandardOutCategory), "missing service");
            Assert.Empty(runtimeSkip.Attachments);
            Assert.Contains(runtimeSkip.Messages, message => message.Text?.Contains("removed trace", StringComparison.Ordinal) == true);
            Assert.Equal(TimeSpan.Zero, skipped.Duration);
            var passed = results["Investigation.Output"];
            foreach (var executed in new[] { failure, error, runtimeSkip, passed })
            {
                Assert.True(executed.StartTime != default && executed.Duration >= TimeSpan.Zero);
                Assert.Equal(executed.Duration, executed.EndTime - executed.StartTime);
            }
            Assert.Equal(VsOutcome.Passed, passed.Outcome);
            VerifyOutput(passed.Messages, "captured output");
            var attachment = Assert.Single(Assert.Single(passed.Attachments).Attachments);
            Assert.Equal(Source, attachment.Uri.LocalPath);
            Assert.Equal("test assembly", attachment.Description);

            void VerifyOutput(IEnumerable<TestResultMessage> messages, string text)
            {
                if (limit == "0")
                {
                    Assert.Empty(messages);
                    return;
                }

                var expected = limit == "4"
                    ? $"{text[..4]}{Environment.NewLine}[NextUnit] Test output truncated.{Environment.NewLine}"
                    : text + Environment.NewLine;
                var message = Assert.Single(messages);
                Assert.Equal(TestResultMessage.StandardOutCategory, message.Category);
                Assert.Equal(expected, message.Text);
            }
        }

        private static TestCase FirstRow => new($"Investigation.Dynamic:{typeof(InvestigationTarget).FullName}.FirstRows[0]",
            new Uri(NextUnitTestExecutor.ExecutorUri), Source);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ForeignProviderCancellation_ReportsErrorAndContinues(bool selected)
        {
            Generated.GeneratedTestRegistry.Reset(false);
            Generated.GeneratedTestRegistry.ProviderFailure = new OperationCanceledException("provider timeout");
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
            var executor = new NextUnitTestExecutor();
            var missing = Path.Combine(Path.GetDirectoryName(Source)!, "missing-nextunit-test-source.dll");
            if (selected)
            {
                executor.RunTests(new[] { FirstRow, new TestCase("Other", FirstRow.ExecutorUri, missing) }, null, handle);
            }
            else
            {
                executor.RunTests(new[] { Source, missing }, null, handle);
            }

            var messages = ((InvestigationFrameworkHandle)handle).Messages;
            Xunit.Assert.Contains(messages, m => m.Level == TestMessageLevel.Error && m.Message.Contains("provider timeout"));
            Xunit.Assert.Contains(messages, m => m.Level == TestMessageLevel.Warning && m.Message.Contains(missing));
        }

        [Fact]
        public void WrappedCriticalFailure_EscapesDiscoveryFilteringAndBothRunPaths()
        {
            Generated.GeneratedTestRegistry.Reset(false);
            var failure = new InvalidOperationException("wrapped", new OutOfMemoryException("synthetic"));
            Generated.GeneratedTestRegistry.ProviderFailure = failure;
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
            var executor = new NextUnitTestExecutor();
            void Verify(Action action) => Xunit.Assert.Same(failure, Xunit.Assert.Throws<InvalidOperationException>(action));

            Verify(() => executor.RunTests(new[] { Source }, null, handle));
            Verify(() => executor.RunTests(new[] { FirstRow }, null, handle));
            Verify(() => new NextUnitTestDiscoverer().DiscoverTests([Source], null!, handle, new DiscoverySink()));
            var context = DispatchProxy.Create<IRunContext, InvestigationRunContext>();
            ((InvestigationRunContext)context).FilterFailure = failure;
            Verify(() => executor.RunTests(new[] { Source }, context, handle));
        }

        private sealed class DiscoverySink : ITestCaseDiscoverySink
        {
            public List<TestCase> Cases { get; } = [];
            public void SendTestCase(TestCase discoveredTest) => Cases.Add(discoveredTest);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void StaticOverload_ExpandsOnlyExplicitlySelectedRows(bool includeRow)
        {
            Generated.GeneratedTestRegistry.Reset(true, overload: true);
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
            var selected = new List<TestCase> { new("Investigation.Dynamic", FirstRow.ExecutorUri, Source) };
            if (includeRow)
            {
                selected.Add(FirstRow);
            }

            new NextUnitTestExecutor().RunTests(selected, null, handle);

            Assert.Equal(1, Generated.GeneratedTestRegistry.OrdinaryBodyCalls);
            Assert.Equal(includeRow ? 1 : 0, Generated.GeneratedTestRegistry.FirstProviderCalls);
            Assert.Equal(0, Generated.GeneratedTestRegistry.SecondProviderCalls);
            Assert.Empty(((InvestigationFrameworkHandle)handle).Messages);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void SelectedReference_NeverFallsBackToAnotherVersionOrADeferredGroup(bool stale, bool deferred)
        {
            var reads = new List<string>();
            var calls = 0;
            var version = "v1";
            ValueTask<TestDataValue<int>?> Load(string key, string revision, CancellationToken token)
            {
                reads.Add(key);
                return new(new TestDataValue<int>(key, revision, 42));
            }
            TestDataDescriptor SourceDescriptor(bool defer) => new()
            {
                BaseId = "Investigation.Dynamic",
                TestClass = typeof(InvestigationTarget),
                MethodName = "Dynamic",
                DataSourceName = "FirstRows",
                RepeatCount = 2,
                DeferredEnumeration = defer,
                TestClassFactory = static (_, _) => new InvestigationTarget(),
                DataSourceProvider = () => new[] { new TestDataReference<int>("A", "v1", Load), new("B", version, Load) },
                TestMethodWithArguments = (_, _, _) =>
                {
                    Interlocked.Increment(ref calls);
                    return Task.CompletedTask;
                }
            };

            Generated.GeneratedTestRegistry.Reset(false);
            Generated.GeneratedTestRegistry.TestDataDescriptors = [SourceDescriptor(false)];
            var discovery = new DiscoverySink();
            var logger = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
            new NextUnitTestDiscoverer().DiscoverTests([Source], null!, logger, discovery);
            Assert.Empty(reads);
            var chosen = Assert.Single(discovery.Cases, test => test.FullyQualifiedName.EndsWith("[ref-B.v1]#1", StringComparison.Ordinal));
            var ordinary = Assert.Single(discovery.Cases, test => test.FullyQualifiedName == "Investigation.Ordinary");
            version = stale ? "v2" : "v1";
            Generated.GeneratedTestRegistry.TestDataDescriptors = [SourceDescriptor(deferred)];
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
            new NextUnitTestExecutor().RunTests([ordinary, chosen], null, handle);
            var state = (InvestigationFrameworkHandle)handle;
            if (stale || deferred)
            {
                Assert.Equal(2, state.Results.Count);
                var skipped = Assert.Single(state.Results, result => result.Outcome == VsOutcome.Skipped);
                Assert.Equal(ordinary.Id, skipped.TestCase.Id);
                Assert.Contains("reference is missing", skipped.ErrorMessage!);
                var failed = Assert.Single(state.Results, result => result.Outcome == VsOutcome.Failed);
                Assert.Equal(chosen.Id, failed.TestCase.Id);
                Assert.Contains("Refresh test discovery", failed.ErrorMessage!);
                Assert.Empty(reads);
                Assert.Equal(0, calls);
                var message = Assert.Single(state.Messages);
                Assert.Equal(TestMessageLevel.Error, message.Level);
                Assert.Equal(message.Message, failed.ErrorMessage);
            }
            else
            {
                Assert.Empty(state.Messages);
                Assert.Equal("B", Assert.Single(reads));
                Assert.Equal(1, calls);
                Assert.Equal(2, state.Results.Count);
            }
        }

        [Fact]
        public void SelectedRowMissingSinceDiscovery_ReportsIdAndRunsRemainingCases()
        {
            Generated.GeneratedTestRegistry.Reset(false);
            var discovery = new DiscoverySink();
            var logger = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
            new NextUnitTestDiscoverer().DiscoverTests([Source], null!, logger, discovery);
            Assert.Equal(2, discovery.Cases.Count);
            Generated.GeneratedTestRegistry.EmptyRows = true;
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
            new NextUnitTestExecutor().RunTests(discovery.Cases, null, handle);

            var state = (InvestigationFrameworkHandle)handle;
            Assert.Equal("Investigation.Ordinary", Assert.Single(state.Results).TestCase.FullyQualifiedName);
            var message = Assert.Single(state.Messages);
            Assert.Equal(TestMessageLevel.Error, message.Level);
            Assert.Contains("FirstRows[0]", message.Message);
        }

        [Fact]
        public void SelectedBaseId_PreservesDescriptorExpansionFallback()
        {
            Generated.GeneratedTestRegistry.Reset(includeSecondProvider: true);
            var handle = DispatchProxy.Create<IFrameworkHandle, InvestigationFrameworkHandle>();
            var selected = new TestCase("Investigation.Dynamic", new Uri(NextUnitTestExecutor.ExecutorUri), Source);

            new NextUnitTestExecutor().RunTests(new[] { selected }, null, handle);

            Assert.Equal(1, Generated.GeneratedTestRegistry.FirstProviderCalls);
            Assert.Equal(1, Generated.GeneratedTestRegistry.SecondProviderCalls);
            Assert.Empty(((InvestigationFrameworkHandle)handle).Results);
        }
    }

    public class InvestigationRunContext : DispatchProxy
    {
        public int FilterRequests { get; private set; }
        public int FilterMatches { get; private set; }
        public string[] SupportedProperties { get; private set; } = [];
        public Func<string, TestProperty?>? PropertyResolver { get; private set; }
        public Func<TestCase, Func<string, object?>, bool>? Matcher { get; set; }
        public Exception? FilterFailure { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == "GetTestCaseFilter")
            {
                FilterRequests++;
                if (FilterFailure is not null)
                {
                    throw FilterFailure;
                }

                SupportedProperties = ((IEnumerable<string>)args![0]!).ToArray();
                PropertyResolver = (Func<string, TestProperty?>)args[1]!;
                var filter = DispatchProxy.Create<ITestCaseFilterExpression, InvestigationRejectAllFilter>();
                ((InvestigationRejectAllFilter)filter).OnMatch = () => FilterMatches++;
                ((InvestigationRejectAllFilter)filter).Matcher = Matcher;
                return filter;
            }

            return targetMethod?.ReturnType == typeof(bool) ? false : null;
        }
    }

    public class InvestigationRejectAllFilter : DispatchProxy
    {
        public Action? OnMatch { get; set; }
        public Func<TestCase, Func<string, object?>, bool>? Matcher { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == "MatchTestCase")
            {
                OnMatch?.Invoke();
                return Matcher?.Invoke((TestCase)args![0]!, (Func<string, object?>)args[1]!) ?? false;
            }

            return "FullyQualifiedName=NoSuchTest";
        }
    }

    public class InvestigationFrameworkHandle : DispatchProxy
    {
        public ConcurrentBag<TestResult> Results { get; } = [];
        public ConcurrentBag<(TestMessageLevel Level, string Message)> Messages { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == "RecordResult" && args?[0] is TestResult result)
            {
                Results.Add(result);
            }
            else if (targetMethod?.Name == "SendMessage")
            {
                Messages.Add(((TestMessageLevel)args![0]!, (string)args[1]!));
            }

            return targetMethod?.ReturnType == typeof(bool) ? false : null;
        }
    }

    public sealed class InvestigationTarget
    {
    }
}

namespace NextUnit.Generated
{
    public static class GeneratedTestRegistry
    {
        private static int _firstProviderCalls;
        private static int _secondProviderCalls;
        private static int _ordinaryBodyCalls;
        private static int _dynamicBodyCalls;
        public static int FirstProviderCalls => Volatile.Read(ref _firstProviderCalls);
        public static int SecondProviderCalls => Volatile.Read(ref _secondProviderCalls);
        public static int OrdinaryBodyCalls => Volatile.Read(ref _ordinaryBodyCalls);
        public static int DynamicBodyCalls => Volatile.Read(ref _dynamicBodyCalls);
        public static IReadOnlyList<TestCaseDescriptor> TestCases { get; private set; } = [];
        public static IReadOnlyList<TestDataDescriptor> TestDataDescriptors { get; internal set; } = [];
        public static ConcurrentQueue<string> DependencyExecutions { get; } = [];

        public static Exception? ProviderFailure { get; set; }
        public static bool EmptyRows { get; set; }

        public static void Clear()
        {
            ProviderFailure = null;
            EmptyRows = false;
            TestCases = [];
            TestDataDescriptors = [];
            DependencyExecutions.Clear();
        }

        public static void ResetAsyncCase()
        {
            Clear();
            TestCases = [new TestCaseDescriptor
            {
                Id = new("Investigation.Async"),
                DisplayName = "Async",
                TestClass = typeof(TestAdapter.Tests.InvestigationTarget),
                TestClassFactory = static (_, _) => new TestAdapter.Tests.InvestigationTarget(),
                Parallel = new ParallelInfo { ParallelLimit = 1 },
                TestMethod = static async (_, _) => await Task.Yield()
            }];
        }

        public static void ResetOutcomeCases(string path, Exception? error = null)
        {
            Clear();
            TestCases =
            [
                CreateCase("Assertion", () => throw new AssertionFailedException("assertion failed", new Exception("inner detail"))),
                CreateCase("Error", () => throw error ?? new InvalidOperationException("unexpected error")),
                CreateCase("Skip", () => throw new InvalidOperationException("Skipped body ran"), "disabled"),
                CreateCase("RuntimeSkip", () =>
                {
                    var context = Core.TestContext.Current!;
                    context.Output.WriteLine("missing service");
                    var temporary = Path.GetTempFileName();
                    try
                    {
                        context.AttachArtifact(temporary, "removed trace");
                    }
                    finally
                    {
                        File.Delete(temporary);
                    }
                    throw new TestSkippedException("offline");
                }),
                CreateCase("Output", () =>
                {
                    var context = Core.TestContext.Current!;
                    context.Output.WriteLine("captured output");
                    context.AttachArtifact(path, "test assembly");
                })
            ];

            static TestCaseDescriptor CreateCase(string name, Action body, string? skipReason = null) => new()
            {
                Id = new TestCaseId($"Investigation.{name}"),
                DisplayName = name,
                TestClass = typeof(TestAdapter.Tests.InvestigationTarget),
                TestClassFactory = static (_, _) => new TestAdapter.Tests.InvestigationTarget(),
                IsSkipped = skipReason is not null,
                SkipReason = skipReason,
                TestMethod = (_, _) =>
                {
                    body();
                    return Task.CompletedTask;
                }
            };
        }

        public static void ResetDependencyCases()
        {
            Clear();
            TestCases =
            [
                CreateDependencyCase("Prerequisite"),
                CreateDependencyCase("Dependent", "Prerequisite"),
                CreateDependencyCase("Independent")
            ];
        }

        private static TestCaseDescriptor CreateDependencyCase(string name, params string[] prerequisites) => new()
        {
            Id = new TestCaseId($"Investigation.{name}"),
            DisplayName = name,
            Dependencies = prerequisites.Select(prerequisite => new TestCaseId($"Investigation.{prerequisite}")).ToArray(),
            TestClass = typeof(TestAdapter.Tests.InvestigationTarget),
            TestClassFactory = static (_, _) => new TestAdapter.Tests.InvestigationTarget(),
            TestMethod = (_, _) =>
            {
                DependencyExecutions.Enqueue(name);
                return Task.CompletedTask;
            }
        };

        public static void Reset(bool includeSecondProvider, bool typedRow = false, bool deferred = false, bool repeated = false, bool explicitTests = false, bool overload = false)
        {
            Clear();
            _firstProviderCalls = 0;
            _secondProviderCalls = 0;
            _ordinaryBodyCalls = 0;
            _dynamicBodyCalls = 0;
            TestCases =
            [
                new TestCaseDescriptor
                {
                    Id = new TestCaseId(overload ? "Investigation.Dynamic" : "Investigation.Ordinary"),
                    DisplayName = "Ordinary",
                    IsExplicit = explicitTests,
                    TestClass = typeof(TestAdapter.Tests.InvestigationTarget),
                    TestClassFactory = static (_, _) => new TestAdapter.Tests.InvestigationTarget(),
                    TestMethod = static (_, _) =>
                    {
                        Interlocked.Increment(ref _ordinaryBodyCalls);
                        return Task.CompletedTask;
                    }
                }
            ];
            var descriptors = new List<TestDataDescriptor> { CreateDataDescriptor("FirstRows", false, typedRow, deferred, repeated, explicitTests) };
            if (includeSecondProvider)
            {
                descriptors.Add(CreateDataDescriptor("SecondRows", true, typedRow, deferred, repeated, explicitTests));
            }

            TestDataDescriptors = descriptors;
        }

        private static TestDataDescriptor CreateDataDescriptor(string memberName, bool second, bool typedRow, bool deferred, bool repeated, bool explicitTests) => new()
        {
            BaseId = "Investigation.Dynamic",
            DisplayName = "Dynamic",
            IsExplicit = explicitTests,
            TestClass = typeof(TestAdapter.Tests.InvestigationTarget),
            MethodName = "Dynamic",
            DataSourceName = memberName,
            DeferredEnumeration = deferred,
            RepeatCount = repeated ? 2 : null,
            TestClassFactory = static (_, _) => new TestAdapter.Tests.InvestigationTarget(),
            DataSourceProvider = () =>
            {
                if (second)
                {
                    Interlocked.Increment(ref _secondProviderCalls);
                }
                else
                {
                    Interlocked.Increment(ref _firstProviderCalls);
                }

                if (ProviderFailure is { } failure)
                {
                    throw failure;
                }

                if (EmptyRows)
                {
                    return Array.Empty<object[]>();
                }

                return typedRow
                    ? new object[] { new TestDataRow<int>(42, displayName: "row-only display name", categories: ["RowCategory"], tags: ["RowTag"]) }
                    : new[] { new object[] { 42 } };
            },
            TestMethodWithArguments = static (_, _, _) =>
            {
                Interlocked.Increment(ref _dynamicBodyCalls);
                return Task.CompletedTask;
            }
        };
    }
}
