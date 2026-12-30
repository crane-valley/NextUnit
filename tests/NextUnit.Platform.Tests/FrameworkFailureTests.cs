using Microsoft.Testing.Extensions.TrxReport.Abstractions;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Messages;
using Microsoft.Testing.Platform.Requests;
using Microsoft.Testing.Platform.TestHost;
using NextUnit.Core;
using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

[NotInParallel(FilterEnvironmentConstraint.Key)]
public sealed class FrameworkFailureTests
{
    private static readonly SessionUid _session = new("failure-probe");

    [Test]
    public void TrxReporting_PreservesAnErrorAfterOtherProperties()
    {
        var test = Case("Error", () => { });
        var error = new ErrorTestNodeStateProperty(new InvalidOperationException("bad input", new FormatException("invalid date")));
        var node = TestNodeFactory.CreateDetailed(test, [new StandardOutputProperty("trace"), error], includeTrx: true);

        var exception = Assert.Single(node.Properties.OfType<TrxExceptionProperty>());
        Assert.Equal("bad input", exception.Message);
        Assert.Contains("invalid date", exception.StackTrace!);
    }

    [Test]
    public async Task TrxReporting_PreservesLoaderDiagnosticsAsync()
    {
        var test = Case("Load", () => throw new System.Reflection.ReflectionTypeLoadException(
            [null], [new TypeLoadException("missing dependency")]));
        using var scope = new RegistryScope(new Registry { TestCases = [test] });
        var capabilities = new NextUnitFrameworkCapabilities();
        Assert.Single(capabilities.Capabilities.OfType<ITrxReportCapability>()).Enable();
        using var framework = FilterEnvironmentConstraint.CreateFramework(capabilities);
        var bus = new RecordingMessageBus();
        await framework.RunAsync(_session, bus, CancellationToken.None, new NopFilter());
        var node = Assert.Single(bus.TestNodeUpdates).TestNode;
        Assert.Contains("missing dependency", Assert.Single(node.Properties.OfType<TrxExceptionProperty>()).StackTrace!);
    }

    [Test]
    [Arguments("")]
    [Arguments("4")]
    [Arguments("0")]
    public async Task RuntimeSkipRetainsOutputAndTimeAsync(string limit)
    {
        using var outputLimit = EnvironmentVariableGuard.Set("NEXTUNIT_MAX_OUTPUT_CHARS", limit);
        var test = Case("Skip", () =>
        {
            TestContext.Current!.Output.WriteLine("missing service");
            Assert.Skip("offline");
        });
        using var scope = new RegistryScope(new Registry { TestCases = [test] });
        var capabilities = new NextUnitFrameworkCapabilities();
        Assert.Single(capabilities.Capabilities.OfType<ITrxReportCapability>()).Enable();
        using var framework = FilterEnvironmentConstraint.CreateFramework(capabilities);
        var bus = new RecordingMessageBus();
        await framework.RunAsync(_session, bus, CancellationToken.None, new NopFilter());
        var properties = Assert.Single(bus.TestNodeUpdates).TestNode.Properties;
        Assert.Single(properties.OfType<SkippedTestNodeStateProperty>());
        var metadata = properties.OfType<TestMetadataProperty>().Where(p => p.Key == "TestOutput");
        if (limit == "0")
        {
            Assert.Empty(properties.OfType<StandardOutputProperty>());
            Assert.Empty(properties.OfType<TrxMessagesProperty>());
            Assert.Empty(metadata);
        }
        else
        {
            var expected = limit == "4"
                ? $"miss{Environment.NewLine}[NextUnit] Test output truncated.{Environment.NewLine}"
                : $"missing service{Environment.NewLine}";
            Assert.Equal(expected, Assert.Single(properties.OfType<StandardOutputProperty>()).StandardOutput);
            var messages = Assert.Single(properties.OfType<TrxMessagesProperty>()).Messages;
            Assert.Equal(expected, Assert.Single(messages.OfType<StandardOutputTrxMessage>()).Message);
            Assert.Equal(expected, Assert.Single(metadata).Value);
        }
        var timing = Assert.Single(properties.OfType<TimingProperty>()).GlobalTiming;
        Assert.True(timing.StartTime != default && timing.Duration >= TimeSpan.Zero);
        Assert.Equal(timing.Duration, timing.EndTime - timing.StartTime);
    }

    [Test]
    public async Task TrxReporting_EnrichesResultsOnlyWhenEnabledAsync()
    {
        using var outputLimit = EnvironmentVariableGuard.Set("NEXTUNIT_MAX_OUTPUT_CHARS", null);
        using var scope = new RegistryScope(new Registry
        {
            TestCases = [Case("Failure", () =>
            {
                TestContext.Current!.Output.WriteLine("trace");
                Assert.True(false, "check failed");
            }), Case("Error", () => throw new InvalidOperationException("bad input"))]
        });
        var capabilities = new NextUnitFrameworkCapabilities();
        using var framework = FilterEnvironmentConstraint.CreateFramework(capabilities);
        var trx = Assert.Single(capabilities.Capabilities.OfType<ITrxReportCapability>());
        Assert.True(trx.IsSupported);
        var discovery = new RecordingMessageBus();
        await framework.DiscoverAsync(_session, discovery, CancellationToken.None);
        Assert.Equal(2, discovery.TestNodeUpdates.Count);
        foreach (var update in discovery.TestNodeUpdates)
        {
            Assert.Empty(update.TestNode.Properties.OfType<TrxFullyQualifiedTypeNameProperty>());
        }

        var plain = new RecordingMessageBus();
        await framework.RunAsync(_session, plain, CancellationToken.None, new NopFilter());
        Assert.Equal(2, plain.TestNodeUpdates.Count);
        foreach (var update in plain.TestNodeUpdates)
        {
            var properties = update.TestNode.Properties;
            Assert.Empty(properties.OfType<TrxFullyQualifiedTypeNameProperty>());
            Assert.Empty(properties.OfType<TrxExceptionProperty>());
            Assert.Empty(properties.OfType<TrxMessagesProperty>());
        }

        trx.Enable();
        var enabledDiscovery = new RecordingMessageBus();
        await framework.DiscoverAsync(_session, enabledDiscovery, CancellationToken.None);
        Assert.Equal(2, enabledDiscovery.TestNodeUpdates.Count);
        foreach (var update in enabledDiscovery.TestNodeUpdates)
        {
            Assert.Single(update.TestNode.Properties.OfType<TrxFullyQualifiedTypeNameProperty>());
            Assert.Empty(update.TestNode.Properties.OfType<TrxExceptionProperty>());
        }

        var bus = new RecordingMessageBus();
        await framework.RunAsync(_session, bus, CancellationToken.None, new NopFilter());
        Assert.Equal(2, bus.TestNodeUpdates.Count);
        foreach (var update in bus.TestNodeUpdates)
        {
            var node = update.TestNode;
            Assert.True(Assert.Single(node.Properties.OfType<TimingProperty>()).GlobalTiming.StartTime != default);
            var exception = Assert.Single(node.Properties.OfType<TrxExceptionProperty>());
            Assert.Equal(typeof(object).FullName, Assert.Single(node.Properties.OfType<TrxFullyQualifiedTypeNameProperty>()).FullyQualifiedTypeName);
            Assert.Equal(node.Uid.Value == "Failure" ? "check failed" : "bad input", exception.Message);
            Assert.False(string.IsNullOrEmpty(exception.StackTrace));
            if (node.Uid.Value == "Failure")
            {
                var messages = Assert.Single(node.Properties.OfType<TrxMessagesProperty>());
                var output = Assert.Single(messages.Messages.OfType<StandardOutputTrxMessage>());
                Assert.Equal("trace", output.Message?.TrimEnd());
            }
            else
            {
                Assert.Empty(node.Properties.OfType<TrxMessagesProperty>());
            }
        }
    }

    [Test]
    public async Task FailedSessionSetup_BlocksSelectedBodiesUntilSuccessfulRetryAsync()
    {
        var attempts = 0;
        var runs = 0;
        var closed = 0;
        var registry = new Registry
        {
            TestCases = [Case("First", () => runs++), Case("Second", () => runs++),
                Case("Disabled", () => runs++).WithSkipReason("disabled")],
            GlobalBeforeSessionMethods = [(_, _) => ++attempts == 1 ? throw new InvalidOperationException("session failed") : Task.CompletedTask],
            GlobalAfterSessionMethods = [(_, _) => { closed++; return Task.CompletedTask; }]
        };
        using var scope = new RegistryScope(registry);
        using var framework = FilterEnvironmentConstraint.CreateFramework();
        var filter = new TestNodeUidListFilter([new TestNodeUid("First")]);
        Assert.False((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
        var bus = new RecordingMessageBus();
        await framework.RunAsync(_session, bus, CancellationToken.None, filter);
        var node = Assert.Single(bus.TestNodeUpdates).TestNode;
        Assert.Equal("First", node.Uid.Value);
        Assert.Equal("session failed", Assert.Single(node.Properties.OfType<ErrorTestNodeStateProperty>()).Exception!.Message);
        var disabled = new RecordingMessageBus();
        await framework.RunAsync(_session, disabled, CancellationToken.None, new TestNodeUidListFilter([new TestNodeUid("Disabled")]));
        Assert.Single(Assert.Single(disabled.TestNodeUpdates).TestNode.Properties.OfType<SkippedTestNodeStateProperty>());
        Assert.Equal(0, runs);

        Assert.Equal(0, closed);
        Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
        Assert.Equal(1, closed);
        await framework.RunAsync(_session, bus, CancellationToken.None, filter);
        Assert.Equal(1, runs);
        Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
        Assert.Equal(2, closed);
    }

    [Test]
    public async Task AssemblySetupFailure_ReportsExpandedCasesAndRunsBothTeardownsAsync()
    {
        var bodies = 0;
        var cleanup = new List<string>();
        var registry = new Registry
        {
            TestCases = [Case("First", () => bodies++), Case("Second", () => bodies++)],
            TestDataDescriptors = [new TestDataDescriptor
            {
                BaseId = "Rows",
                TestClass = typeof(object),
                DeferredEnumeration = true,
                DataSourceName = "Missing",
                TestMethodWithArguments = static (_, _, _) => Task.CompletedTask,
                DataSourceProvider = static () => throw new InvalidOperationException("no rows")
            }],
            GlobalBeforeAssemblyMethods = [static (_, _) => throw new InvalidOperationException("assembly failed")],
            GlobalAfterAssemblyMethods = [(_, _) => { cleanup.Add("assembly"); return Task.CompletedTask; }],
            GlobalAfterSessionMethods = [(_, _) => { cleanup.Add("session"); return Task.CompletedTask; }]
        };
        using var scope = new RegistryScope(registry);
        using var framework = FilterEnvironmentConstraint.CreateFramework();
        Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
        var bus = new RecordingMessageBus();
        await framework.RunAsync(_session, bus, CancellationToken.None, new NopFilter());
        Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
        Assert.Equal(0, bodies);
        Assert.Equal("assembly,session", string.Join(",", cleanup));
        var errors = bus.TestNodeUpdates.Select(update =>
            Assert.Single(update.TestNode.Properties.OfType<ErrorTestNodeStateProperty>()).Exception!.Message).ToList();
        Assert.Equal(3, errors.Count);
        Assert.Equal(2, errors.Count(message => message == "assembly failed"));
        Assert.Contains("no rows", errors);
    }

    [Test]
    public async Task FailedSetup_PreservesStaticSkipsAndSurfacesTheFailureAsync()
    {
        var skipped = Case("Skipped", () => Assert.True(false)).WithSkipReason("disabled");
        var registry = new Registry
        {
            TestCases = [skipped],
            GlobalBeforeAssemblyMethods = [static (_, _) => throw new InvalidOperationException("assembly failed")]
        };
        using var scope = new RegistryScope(registry);
        using var framework = FilterEnvironmentConstraint.CreateFramework();
        Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
        var bus = new RecordingMessageBus();
        await framework.RunAsync(_session, bus, CancellationToken.None, new NopFilter());
        Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
        Assert.Equal(2, bus.TestNodeUpdates.Count);
        Assert.Single(bus.TestNodeUpdates[0].TestNode.Properties.OfType<SkippedTestNodeStateProperty>());
        var error = Assert.Single(bus.TestNodeUpdates[1].TestNode.Properties.OfType<ErrorTestNodeStateProperty>());
        Assert.Equal("assembly failed", error.Explanation);
    }

    [Test]
    public async Task FailedEnumeration_IsNotRetriedAndReleasesSharedSourceAsync()
    {
        var reads = 0;
        var disposals = 0;
        var registry = new Registry
        {
            ClassDataSourceDescriptors = [new ClassDataSourceDescriptor
            {
                TestClass = typeof(object),
                SharedType = SharedType.PerSession,
                DataSourceTypes = [typeof(Source)],
                DataSourceFactories = [() => new Source(() => disposals++)],
                DataSourceRowReaders = [_ => { reads++; throw new InvalidOperationException("enumeration failed"); }]
            }],
            GlobalAfterSessionMethods = [static (_, _) => throw new InvalidOperationException("unpaired teardown")]
        };
        using var scope = new RegistryScope(registry);
        using var framework = FilterEnvironmentConstraint.CreateFramework();
        var result = await framework.CreateTestSessionAsync(CancellationToken.None);
        Assert.False(result.IsSuccess);
        Assert.Contains("enumeration failed", result.ErrorMessage!);
        var bus = new RecordingMessageBus();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            framework.DiscoverAsync(_session, bus, new CancellationToken(true)));
        await framework.DiscoverAsync(_session, bus, CancellationToken.None);
        await framework.RunAsync(_session, bus, CancellationToken.None, new NopFilter());
        Assert.Empty(bus.TestNodeUpdates);
        Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
        Assert.Equal(1, reads);
        Assert.Equal(1, disposals);
    }

    [Test]
    public async Task ErrorExplanation_IncludesOnlyPrintableSelectionIdsAsync()
    {
        var nested = new InvalidOperationException("bad input", new FormatException("invalid date"));
        var tests = new[]
        {
            Case("Printable[2]", () => throw nested),
            Case("Control\nCharacter", () => throw new InvalidOperationException("bad ID")),
            Case("Line\u2028Separator", () => throw new InvalidOperationException("bad ID"))
        };
        using var scope = new RegistryScope(new Registry { TestCases = tests });
        using var framework = FilterEnvironmentConstraint.CreateFramework();
        var bus = new RecordingMessageBus();
        await framework.RunAsync(_session, bus, CancellationToken.None, new NopFilter());

        var errors = bus.TestNodeUpdates.ToDictionary(update => update.TestNode.Uid.Value,
            update => Assert.Single(update.TestNode.Properties.OfType<ErrorTestNodeStateProperty>()));
        var error = errors["Printable[2]"];
        Assert.Equal($"bad input{Environment.NewLine}Test UID: Printable[2]", error.Explanation);
        Assert.Same(nested, error.Exception);
        Assert.Equal("bad ID", errors["Control\nCharacter"].Explanation);
        Assert.Equal("bad ID", errors["Line\u2028Separator"].Explanation);
    }

    [Test]
    public async Task AssertionFailure_PublishesExceptionOutputAndArtifactAsync()
    {
        using var outputLimit = EnvironmentVariableGuard.Set("NEXTUNIT_MAX_OUTPUT_CHARS", null);
        var path = typeof(FrameworkFailureTests).Assembly.Location;
        var test = Case("Failed", () =>
        {
            TestContext.Current!.Output.WriteLine("captured");
            TestContext.Current.AttachArtifact(Path.GetRelativePath(Environment.CurrentDirectory, path), "binary");
            var temporary = Path.GetTempFileName();
            try
            {
                TestContext.Current.AttachArtifact(temporary, "removed before publication");
            }
            finally
            {
                File.Delete(temporary);
            }

            Assert.True(false);
        });
        using var scope = new RegistryScope(new Registry { TestCases = [test] });
        using var framework = FilterEnvironmentConstraint.CreateFramework();
        var bus = new RecordingMessageBus();
        await framework.RunAsync(_session, bus, CancellationToken.None, new NopFilter());
        var properties = Assert.Single(bus.TestNodeUpdates).TestNode.Properties;
        var failure = Assert.Single(properties.OfType<FailedTestNodeStateProperty>());
        Assert.True(failure.Exception is AssertionFailedException);
        Assert.Equal($"{failure.Exception!.Message}{Environment.NewLine}Test UID: Failed", failure.Explanation);
        Assert.False(failure.Exception.Message.Contains("Test UID", StringComparison.Ordinal));
        Assert.Contains(nameof(FrameworkFailureTests), failure.Exception!.StackTrace!);
        Assert.Contains("captured", Assert.Single(properties.OfType<StandardOutputProperty>()).StandardOutput);
        var artifact = Assert.Single(properties.OfType<FileArtifactProperty>());
        Assert.Equal(path, artifact.FileInfo.FullName);
        Assert.Equal("binary", artifact.Description);
        var metadata = properties.OfType<TestMetadataProperty>().ToDictionary(property => property.Key, property => property.Value);
        Assert.Equal(7, metadata.Count);
        Assert.Equal("application/octet-stream", metadata["Artifact[0].MimeType"]);
        Assert.True(metadata.ContainsKey("Artifact[1].MimeType"));
    }

    [Test]
    public async Task ReplayBatch_RejectsAmbiguityAndMissingInvokersBeforeSetupAsync()
    {
        var calls = 0;
        var first = Case("First", () => calls++);
        var other = Case("Other", () => calls++);
        foreach (var cases in new TestCaseDescriptor[][]
        {
            [first, other, first],
            [first, new TestCaseDescriptor { Id = new("Other") }],
            [first, Case("other", () => calls++)]
        })
        {
            using var scope = new RegistryScope(new Registry
            {
                TestCases = cases,
                GlobalBeforeSessionMethods = [(_, _) => { calls++; return Task.CompletedTask; }]
            });
            using var framework = FilterEnvironmentConstraint.CreateFramework(services: new BatchOptions("First", "Other"));
            Assert.False((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
            var bus = new RecordingMessageBus();
            await framework.RunAsync(_session, bus, CancellationToken.None, new NopFilter());
            Assert.Empty(bus.TestNodeUpdates);
            Assert.Equal(0, calls);
        }
    }

    [Test]
    public async Task SingleCliUid_LeavesDiscoveryAndOtherRequestsCompleteAsync()
    {
        var providers = 0;
        var disposals = 0;
        var setups = 0;
        var runs = 0;
        var shared = SharedSourceRegistry(() =>
        {
            Assert.Equal(1, setups);
            providers++;
            return new Source(() => disposals++);
        }, static _ => [1]);
        using var scope = new RegistryScope(new Registry
        {
            TestCases = [Case("First", () => runs++), Case("Other", () => runs += 10)],
            ClassDataSourceDescriptors = shared.ClassDataSourceDescriptors,
            GlobalBeforeSessionMethods = [(_, _) => { setups++; return Task.CompletedTask; }]
        });
        using var framework = FilterEnvironmentConstraint.CreateFramework(services: new FilterOptions(["First"]));
        Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
        Assert.Equal(1, setups);
        Assert.Equal(0, providers);
        var bus = new RecordingMessageBus();
        await framework.RunAsync(_session, bus, CancellationToken.None, new TestNodeUidListFilter([new("First")]));
        Assert.Equal(1, runs);
        Assert.Equal(0, providers);
        Assert.Equal("First", Assert.Single(bus.TestNodeUpdates).TestNode.Uid.Value);

        // Requests from the same host must still see the registry that supplied session setup.
        using var replacement = new RegistryScope(new Registry());
        var discovered = new RecordingMessageBus();
        await framework.DiscoverAsync(_session, discovered, CancellationToken.None);
        Assert.Equal(3, discovered.TestNodeUpdates.Count);
        var other = new RecordingMessageBus();
        await framework.RunAsync(_session, other, CancellationToken.None, new TestNodeUidListFilter([new("Other")]));
        Assert.Equal("Other", Assert.Single(other.TestNodeUpdates).TestNode.Uid.Value);
        Assert.Equal(11, runs);
        Assert.Equal(1, setups);
        Assert.Equal(1, providers);
        Assert.Equal(0, disposals);
        Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
        Assert.Equal(1, disposals);
    }

    [Test]
    [Arguments("success")]
    [Arguments("skip")]
    [Arguments("failure")]
    [Arguments("retry")]
    public async Task SingleCliUid_OverlappingRequestsWaitForSetupAsync(string outcome)
    {
        var timeout = TimeSpan.FromSeconds(10);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failFirst = outcome == "retry";
        var succeeds = outcome is "success" or "retry";
        var providers = 0;
        var runs = 0;
        var source = SharedSourceRegistry(() =>
        {
            providers++;
            return new Source(static () => { });
        }, static _ => [1]);
        using var scope = new RegistryScope(new Registry
        {
            TestCases = [Case("First", () => runs++)],
            ClassDataSourceDescriptors = source.ClassDataSourceDescriptors,
            GlobalBeforeSessionMethods = [async (_, _) =>
            {
                if (failFirst)
                {
                    failFirst = false;
                    throw new InvalidOperationException("first setup failed");
                }

                entered.SetResult();
                await resume.Task.WaitAsync(timeout);
                if (outcome == "skip")
                {
                    Assert.Skip("session skipped");
                }
                if (outcome == "failure")
                {
                    throw new InvalidOperationException("session setup failed");
                }
            }]
        });
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            using var framework = FilterEnvironmentConstraint.CreateFramework(services: new FilterOptions(["First"], report: path));
            if (outcome == "retry")
            {
                Assert.False((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
            }
            var opening = framework.CreateTestSessionAsync(CancellationToken.None);
            await entered.Task.WaitAsync(timeout);
            var bus = new RecordingMessageBus();
            var run = framework.RunAsync(_session, bus, CancellationToken.None, new TestNodeUidListFilter([new("First")]));
            var discovery = new RecordingMessageBus();
            var listing = framework.DiscoverAsync(_session, discovery, CancellationToken.None);
            try
            {
                Assert.False(run.IsCompleted);
                Assert.False(listing.IsCompleted);
                using var canceled = new CancellationTokenSource();
                var waiter = framework.DiscoverAsync(_session, new RecordingMessageBus(), canceled.Token);
                canceled.Cancel();
                await Assert.ThrowsAsync<OperationCanceledException>(() => waiter.WaitAsync(timeout));
                Assert.Equal(0, providers);
                Assert.Equal(0, runs);
            }
            finally
            {
                resume.TrySetResult();
            }

            Assert.Equal(outcome != "failure", (await opening.WaitAsync(timeout)).IsSuccess);
            await Task.WhenAll(listing, run).WaitAsync(timeout);
            var node = Assert.Single(bus.TestNodeUpdates).TestNode;
            Assert.Equal("First", node.Uid.Value);
            if (succeeds)
            {
                Assert.Equal(2, discovery.TestNodeUpdates.Count);
                Assert.Single(node.Properties.OfType<PassedTestNodeStateProperty>());
            }
            else
            {
                Assert.Equal("First", Assert.Single(discovery.TestNodeUpdates).TestNode.Uid.Value);
                if (outcome == "skip")
                {
                    Assert.Single(node.Properties.OfType<SkippedTestNodeStateProperty>());
                }
                else
                {
                    Assert.Single(node.Properties.OfType<ErrorTestNodeStateProperty>());
                }
            }

            Assert.Equal(succeeds ? 1 : 0, providers);
            Assert.Equal(succeeds ? 1 : 0, runs);
            Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
            using var report = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
            Assert.Equal(outcome != "failure", report.RootElement.GetProperty("completed").GetBoolean());
            if (outcome == "failure")
            {
                Assert.Equal("setup", report.RootElement.GetProperty("startupFailure").GetString());
            }
            else
            {
                Assert.False(report.RootElement.TryGetProperty("startupFailure", out _));
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    [Arguments(false, false, true)]
    [Arguments(false, true, true)]
    [Arguments(false, true, false)]
    [Arguments(true, true, true)]
    public async Task SingleCliUid_PreservesKnownSetupFailureAsync(bool cancelSetup, bool cancelRollback, bool cancelRun)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            using var setup = new CancellationTokenSource();
            using var rollback = new CancellationTokenSource();
            var attempts = 0;
            var source = SharedSourceRegistry(() => throw new InvalidOperationException("unexpected provider"), static _ => [1]);
            using var scope = new RegistryScope(new Registry
            {
                TestCases = [Case("First", static () => { })],
                ClassDataSourceDescriptors = source.ClassDataSourceDescriptors,
                GlobalBeforeSessionMethods = [(_, ct) =>
                {
                    attempts++;
                    if (cancelSetup)
                    {
                        setup.Cancel();
                        ct.ThrowIfCancellationRequested();
                    }
                    throw new InvalidOperationException("setup failed");
                }],
                GlobalAfterSessionMethods = [(_, ct) =>
                {
                    if (cancelRollback)
                    {
                        rollback.Cancel();
                        ct.ThrowIfCancellationRequested();
                    }
                    return Task.CompletedTask;
                }]
            });
            using var framework = FilterEnvironmentConstraint.CreateFramework(services: new FilterOptions(["First"], report: path));
            if (cancelSetup)
            {
                await Assert.ThrowsAsync<OperationCanceledException>(() => framework.CreateTestSessionAsync(setup.Token));
            }
            else
            {
                Assert.False((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
            }
            if (cancelRollback)
            {
                var canceled = await Assert.ThrowsAsync<OperationCanceledException>(() => framework.CreateTestSessionAsync(rollback.Token));
                Assert.Equal(rollback.Token, canceled.CancellationToken);
            }

            var bus = new RecordingMessageBus();
            var run = framework.RunAsync(_session, bus, new CancellationToken(cancelRun), new TestNodeUidListFilter([new("First")]));
            if (cancelRun)
            {
                await Assert.ThrowsAsync<OperationCanceledException>(() => run);
                Assert.Empty(bus.TestNodeUpdates);
            }
            else
            {
                await run;
                var node = Assert.Single(bus.TestNodeUpdates).TestNode;
                Assert.Single(node.Properties.OfType<ErrorTestNodeStateProperty>());
                Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
            }

            // A canceled run must publish the failure even before the host closes the session.
            using var report = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
            Assert.False(report.RootElement.GetProperty("completed").GetBoolean());
            Assert.Equal("setup", report.RootElement.GetProperty("startupFailure").GetString());
            if (cancelRun)
            {
                if (cancelRollback)
                {
                    Assert.False((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
                    Assert.Equal(1, attempts);
                }
                Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task SingleCliUid_CanceledRunWhileReportingRollbackFailureAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            using var framework = FilterEnvironmentConstraint.CreateFramework(services: new FilterOptions(["First"], report: path));
            var bus = new RecordingMessageBus();
            Task CancelRunAsync() => framework.RunAsync(_session, bus, new CancellationToken(true), new TestNodeUidListFilter([new("First")]));

            // Local diagnostics format the rollback error after it is recorded, before the opener returns.
            Task? duringRollback = null;
            var failure = new RollbackException("rollback failed") { OnRead = () => duringRollback ??= CancelRunAsync() };
            var source = SharedSourceRegistry(() => throw new InvalidOperationException("unexpected provider"), static _ => [1]);
            using var scope = new RegistryScope(new Registry
            {
                TestCases = [Case("First", static () => { })],
                ClassDataSourceDescriptors = source.ClassDataSourceDescriptors,
                GlobalBeforeSessionMethods = [(_, _) => throw new InvalidOperationException("setup failed")],
                GlobalAfterSessionMethods = [(_, _) => throw failure]
            });
            Assert.False((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
            Assert.False((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
            Assert.Equal(!DiagnosticPolicy.Shared, duringRollback is not null);
            var canceled = duringRollback ?? CancelRunAsync();
            await Assert.ThrowsAsync<OperationCanceledException>(() => canceled);
            Assert.Empty(bus.TestNodeUpdates);
            using var report = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
            Assert.Equal("setup", report.RootElement.GetProperty("startupFailure").GetString());
            Assert.False(report.RootElement.GetProperty("completed").GetBoolean());
            Assert.False((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class RollbackException : Exception
    {
        public RollbackException() { }
        public RollbackException(string message) : base(message) { }
        public RollbackException(string message, Exception innerException) : base(message, innerException) { }

        public Action? OnRead { get; init; }

        public override string Message
        {
            get
            {
                OnRead?.Invoke();
                return base.Message;
            }
        }
    }

    [Test]
    [Arguments(true, false)]
    [Arguments(false, false)]
    [Arguments(false, true)]
    public async Task SingleCliUid_CanceledSetupReleasesWaitersAndAllowsRetryAsync(bool concurrentRetry, bool failedEarlier)
    {
        var timeout = TimeSpan.FromSeconds(10);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        var runs = 0;
        var source = SharedSourceRegistry(() => throw new InvalidOperationException("unexpected provider"), static _ => [1]);
        using var scope = new RegistryScope(new Registry
        {
            TestCases = [Case("First", () => runs++)],
            ClassDataSourceDescriptors = source.ClassDataSourceDescriptors,
            GlobalBeforeSessionMethods = [async (_, ct) =>
            {
                if (++attempts == 1 && failedEarlier)
                {
                    throw new InvalidOperationException("first setup failed");
                }
                if (attempts == (failedEarlier ? 2 : 1))
                {
                    entered.SetResult();
                    await Task.Delay(timeout, ct);
                }
            }]
        });
        using var framework = FilterEnvironmentConstraint.CreateFramework(services: new FilterOptions(["First"]));
        if (failedEarlier)
        {
            Assert.False((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
        }
        using var canceled = new CancellationTokenSource();
        var opening = framework.CreateTestSessionAsync(canceled.Token);
        await entered.Task.WaitAsync(timeout);
        var filter = new TestNodeUidListFilter([new("First")]);
        var waiter = framework.RunAsync(_session, new RecordingMessageBus(), CancellationToken.None, filter);
        var retry = concurrentRetry ? framework.CreateTestSessionAsync(CancellationToken.None) : null;
        canceled.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => opening.WaitAsync(timeout));
        if (retry is null)
        {
            await Assert.ThrowsAsync<OperationCanceledException>(() => waiter.WaitAsync(timeout));
            Assert.Equal(0, runs);
            retry = framework.CreateTestSessionAsync(CancellationToken.None);
            waiter = framework.RunAsync(_session, new RecordingMessageBus(), CancellationToken.None, filter);
        }
        Assert.True((await retry.WaitAsync(timeout)).IsSuccess);
        await waiter.WaitAsync(timeout);
        Assert.Equal(failedEarlier ? 3 : 2, attempts);
        Assert.Equal(1, runs);
        Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
    }

    [Test]
    [Arguments("cancel")]
    [Arguments("close")]
    [Arguments("dispose")]
    public async Task SingleCliUid_AbandonedDiscoveryRemainsCanceledAsync(string reason)
    {
        var timeout = TimeSpan.FromSeconds(10);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        async Task<int[]> ReadAsync(CancellationToken token)
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                entered.SetResult();
                try
                {
                    await Task.Delay(timeout, token);
                }
                finally
                {
                    stopped.TrySetResult(token.IsCancellationRequested);
                }
            }
            return [1];
        }

        using var scope = new RegistryScope(new Registry
        {
            TestCases = [Case("First", static () => { })],
            TestDataDescriptors = [new TestDataDescriptor
            {
                BaseId = "Suite.Case",
                MethodName = "Case",
                DataSourceName = "Rows",
                AsyncDataSourceProvider = ct => AsyncDataSourceAdapter.FromTaskAsync(ReadAsync(ct), ct),
                TestMethodWithArguments = static (_, _, _) => Task.CompletedTask
            }]
        });
        using var framework = FilterEnvironmentConstraint.CreateFramework(services: new FilterOptions(["First"]));
        Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
        using var canceled = new CancellationTokenSource();
        var request = framework.DiscoverAsync(_session, new RecordingMessageBus(), canceled.Token);
        await entered.Task.WaitAsync(timeout);
        if (reason == "close")
        {
            Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None).WaitAsync(timeout)).IsSuccess);
        }
        else if (reason == "dispose")
        {
            framework.Dispose();
        }
        else
        {
            canceled.Cancel();
        }
        await Assert.ThrowsAsync<OperationCanceledException>(() => request.WaitAsync(timeout));
        Assert.True(await stopped.Task.WaitAsync(timeout));
        if (reason != "cancel")
        {
            Assert.False(canceled.IsCancellationRequested);
            return;
        }

        var bus = new RecordingMessageBus();
        await framework.DiscoverAsync(_session, bus, CancellationToken.None).WaitAsync(timeout);
        Assert.Equal(2, attempts);
        Assert.Equal(2, bus.TestNodeUpdates.Count);
        Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task SingleCliUid_LaterDiscoveryFailureStopsTheSessionAsync(bool discover)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            var reads = 0;
            var disposals = 0;
            var runs = 0;
            var shared = SharedSourceRegistry(() => new Source(() => disposals++),
                _ => { reads++; throw new InvalidOperationException("late provider failure"); });
            using var scope = new RegistryScope(new Registry
            {
                TestCases = [Case("First", () => runs++)],
                ClassDataSourceDescriptors = shared.ClassDataSourceDescriptors
            });
            using var framework = FilterEnvironmentConstraint.CreateFramework(services: new FilterOptions(["First"], report: path));
            Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
            var selected = new TestNodeUidListFilter([new("First")]);
            await framework.RunAsync(_session, new RecordingMessageBus(), CancellationToken.None, selected);
            var bus = new RecordingMessageBus();
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => discover
                ? framework.DiscoverAsync(_session, bus, CancellationToken.None)
                : framework.RunAsync(_session, bus, CancellationToken.None, new NopFilter()));
            Assert.Empty(bus.TestNodeUpdates);
            Assert.Contains("Test discovery failed", error.Message);
            await framework.RunAsync(_session, new RecordingMessageBus(), CancellationToken.None, selected);
            var closed = await framework.CloseTestSessionAsync(CancellationToken.None);
            Assert.False(closed.IsSuccess);
            Assert.Contains("Test discovery failed", closed.ErrorMessage!);
            Assert.Equal(1, reads);
            Assert.Equal(1, runs);
            Assert.Equal(1, disposals);
            using var report = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
            Assert.False(report.RootElement.GetProperty("completed").GetBoolean());
            Assert.True(report.RootElement.GetProperty("sessionFailed").GetBoolean());
            Assert.False(report.RootElement.TryGetProperty("startupFailure", out _));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    [Arguments(true, false)]
    [Arguments(true, true)]
    [Arguments(false, false)]
    public async Task SingleCliUid_WaitsForOverlappingDiscoveryAsync(bool openFirst, bool failDiscovery)
    {
        var timeout = TimeSpan.FromSeconds(10);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<int[]> ReadAsync()
        {
            entered.SetResult();
            await resume.Task.WaitAsync(timeout);
            if (failDiscovery)
            {
                throw new InvalidOperationException("late provider failure");
            }
            return [1];
        }

        var runs = 0;
        using var scope = new RegistryScope(new Registry
        {
            TestCases = [Case("First", () => runs++)],
            TestDataDescriptors = [new TestDataDescriptor
            {
                BaseId = "Suite.Case",
                MethodName = "Case",
                DataSourceName = "Rows",
                AsyncDataSourceProvider = ct => AsyncDataSourceAdapter.FromTaskAsync(ReadAsync(), ct),
                TestMethodWithArguments = static (_, _, _) => Task.CompletedTask
            }]
        });
        using var framework = FilterEnvironmentConstraint.CreateFramework(services: new FilterOptions(["First"]));
        async Task OpenAsync() =>
            Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None).WaitAsync(timeout)).IsSuccess);

        if (openFirst)
        {
            await OpenAsync();
        }

        var bus = new RecordingMessageBus();
        var discovery = framework.DiscoverAsync(_session, bus, CancellationToken.None);
        try
        {
            await entered.Task.WaitAsync(timeout);
            if (openFirst)
            {
                using var canceled = new CancellationTokenSource();
                var pending = framework.RunAsync(_session, new RecordingMessageBus(), canceled.Token,
                    new TestNodeUidListFilter([new("First")]));
                canceled.Cancel();
                await Assert.ThrowsAsync<OperationCanceledException>(() => pending.WaitAsync(timeout));
            }

            var waiting = openFirst
                ? framework.RunAsync(_session, new RecordingMessageBus(), CancellationToken.None,
                    new TestNodeUidListFilter([new("First")]))
                : OpenAsync();
            Assert.False(waiting.IsCompleted);
            Assert.Equal(0, runs);
            resume.SetResult();
            if (failDiscovery)
            {
                foreach (var pending in new[] { discovery, waiting })
                {
                    var error = await Assert.ThrowsAsync<InvalidOperationException>(() => pending.WaitAsync(timeout));
                    Assert.Contains("Test discovery failed", error.Message);
                }
                Assert.Empty(bus.TestNodeUpdates);
                Assert.Equal(0, runs);
            }
            else
            {
                await Task.WhenAll(discovery, waiting).WaitAsync(timeout);
                Assert.Equal(2, bus.TestNodeUpdates.Count);
                Assert.Equal(openFirst ? 1 : 0, runs);
            }
        }
        finally
        {
            resume.TrySetResult();
        }

        Assert.Equal(!failDiscovery, (await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
    }

    [Test]
    public async Task SingleCliUid_RequiresAnUnambiguousStandaloneSelectionAsync()
    {
        var first = Case("First", static () => { });
        foreach (var (cases, uids, option) in new (TestCaseDescriptor[], string[], string?)[]
        {
            ([first, first], ["First"], null),
            ([Case("First:Data", static () => { })], ["First:Data"], null),
            ([first], ["Missing"], null),
            ([first], ["First", "First"], null),
            ([first], ["First", "Other"], null),
            ([first], ["First"], "server"),
            ([first], ["First"], "list-tests"),
            ([first], ["First"], NextUnitCommandLineOptionsProvider.AllowPositionalOption),
            ([new TestCaseDescriptor { Id = new("First") }], ["First"], null)
        })
        {
            var providers = 0;
            var shared = SharedSourceRegistry(() =>
            {
                providers++;
                return new Source(static () => { });
            }, static _ => [1]);
            using var scope = new RegistryScope(new Registry
            {
                TestCases = cases,
                ClassDataSourceDescriptors = shared.ClassDataSourceDescriptors
            });
            using var framework = FilterEnvironmentConstraint.CreateFramework(services: new FilterOptions(uids, option));
            Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
            Assert.Equal(1, providers);
            Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
        }
    }

    [Test]
    public async Task ReplayBatch_RejectsPartialRequestWithoutRunningAnyTestAsync()
    {
        var calls = 0;
        using var scope = new RegistryScope(new Registry
        {
            TestCases = [Case("First", () => calls++), Case("Other", () => calls++)]
        });
        using var framework = FilterEnvironmentConstraint.CreateFramework(services: new BatchOptions("First", "Other"));
        Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
        await Assert.ThrowsAsync<InvalidOperationException>(() => framework.RunAsync(
            _session, new RecordingMessageBus(), CancellationToken.None, new TestNodeUidListFilter([new("First")])));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            framework.RunAsync(_session, new RecordingMessageBus(), CancellationToken.None, new NopFilter()));
        Assert.Equal(0, calls);
        Assert.False((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
    }

    [Test]
    public async Task ReplayBatch_PreservesSeparateTeardownErrorsAsync()
    {
        using var scope = new RegistryScope(new Registry
        {
            TestCases = [Case("Only", () => { })],
            GlobalAfterAssemblyMethods = [(_, _) => throw new InvalidOperationException("assembly cleanup")]
        });
        using var framework = FilterEnvironmentConstraint.CreateFramework(services: new BatchOptions("Only"));
        var bus = new RecordingMessageBus();
        Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
        await framework.RunAsync(_session, bus, CancellationToken.None, new NopFilter());
        Assert.Single(bus.TestNodeUpdates.SelectMany(node => node.TestNode.Properties.OfType<PassedTestNodeStateProperty>()));
        var errors = bus.TestNodeUpdates.SelectMany(node => node.TestNode.Properties.OfType<ErrorTestNodeStateProperty>());
        Assert.Equal("assembly cleanup", Assert.Single(errors).Exception!.Message);
        Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
    }

    [Test]
    public async Task ReplayBatch_CancellationDuringLastPublicationCannotSucceedAsync()
    {
        using var run = new CancellationTokenSource();
        using var scope = new RegistryScope(new Registry { TestCases = [Case("Only", () => { })] });
        using var framework = FilterEnvironmentConstraint.CreateFramework(services: new BatchOptions("Only"));
        Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            framework.RunAsync(_session, new CancellingBus(run), run.Token, new NopFilter()));
        var closed = await framework.CloseTestSessionAsync(CancellationToken.None);
        Assert.False(closed.IsSuccess);
        Assert.Contains("NEXTUNIT-BATCH-INCOMPLETE", closed.ErrorMessage!);
    }

    [Test]
    public async Task ReplayBatch_ValidatesEveryArgumentWithoutPrintingItAsync()
    {
        var provider = new NextUnitCommandLineOptionsProvider();
        foreach (var uids in new string[][] { [], [""], ["private", "private"], ["First", "private\n"] })
        {
            var result = await provider.ValidateCommandLineOptionsAsync(new BatchOptions(uids));
            Assert.False(result.IsValid);
            Assert.False(result.ErrorMessage!.Contains("private", StringComparison.Ordinal));
        }
    }

    [Test]
    public async Task UidFilter_RejectsMissingArgumentsAsync()
    {
        var provider = new NextUnitCommandLineOptionsProvider();
        var result = await provider.ValidateCommandLineOptionsAsync(new Options(null, missingUid: true));
        Assert.False(result.IsValid);
        Assert.Contains("--filter-uid", result.ErrorMessage!);
    }

    [Test]
    public async Task RegexValidation_RejectsInvalidPatternsBeforeFrameworkCreationAsync()
    {
        var provider = new NextUnitCommandLineOptionsProvider();
        var option = provider.GetCommandLineOptions().Single(o => o.Name == NextUnitCommandLineOptionsProvider.TestNameRegexOption);
        var invalid = await provider.ValidateOptionArgumentsAsync(option, ["valid", "("]);
        Assert.False(invalid.IsValid);
        Assert.Contains("--test-name-regex", invalid.ErrorMessage!);
        Assert.True((await provider.ValidateOptionArgumentsAsync(option, ["^A{1,2}$"])).IsValid);
    }

    [Test]
    public async Task RegexValidation_UsesTheEffectivePatternSourceAsync()
    {
        using var guard = EnvironmentVariableGuard.Set("NEXTUNIT_TEST_NAME_REGEX", "(");
        var provider = new NextUnitCommandLineOptionsProvider();
        var invalid = await provider.ValidateCommandLineOptionsAsync(new Options(null));
        Assert.False(invalid.IsValid);
        Assert.Contains("NEXTUNIT_TEST_NAME_REGEX", invalid.ErrorMessage!);
        Assert.True((await provider.ValidateCommandLineOptionsAsync(new Options(["^A{1,2}$"]))).IsValid);
    }

    [Test]
    public void RegexEnvironmentPreservesQuantifiersGroupsAndCharacterClasses()
    {
        using var guard = EnvironmentVariableGuard.Set("NEXTUNIT_TEST_NAME_REGEX", @"^Case[0-9]{2,3}$, ^[a,b]$, ^(c,d)$, ^x\,y$, ^z{2,}$");
        var patterns = TestFilterConfigurationLoader.GetRegexPatterns(null);
        Assert.Equal(new[] { "^Case[0-9]{2,3}$", "^[a,b]$", "^(c,d)$", @"^x\,y$", "^z{2,}$" }, patterns.ToArray());
        var config = new TestFilterConfiguration { TestNameRegexPatterns = TestFilterConfigurationLoader.CompileRegexPatterns(patterns) };
        Assert.True(config.ShouldIncludeTest([], [], "Case123"));
        Assert.True(config.ShouldIncludeTest([], [], "x,y"));
        Assert.False(config.ShouldIncludeTest([], [], "Case1"));
        Assert.False(config.ShouldIncludeTest([], [], "Case1234"));
    }

    [Test]
    public void RegexEnvironmentConsumesControlEscapesInsideAndOutsideClasses()
    {
        string[] expected = [@"^\c[$", @"^[\c],]$", @"^[\c\]$", @"^\c\", @"^\c\\ ", "^Smoke$"];
        using var guard = EnvironmentVariableGuard.Set("NEXTUNIT_TEST_NAME_REGEX", string.Join(" , ", expected));

        var patterns = TestFilterConfigurationLoader.GetRegexPatterns(null);
        Assert.Equal(expected, patterns.ToArray());
        var compiled = TestFilterConfigurationLoader.CompileRegexPatterns(patterns);
        Assert.True(compiled[0].IsMatch("\u001b"));
        Assert.True(compiled[1].IsMatch("\u001d"));
        Assert.True(compiled[1].IsMatch(","));
        Assert.True(compiled[2].IsMatch("\u001c"));
        Assert.True(compiled[3].IsMatch("\u001c"));
        Assert.True(compiled[4].IsMatch("\u001c "));
        Assert.False(compiled[4].IsMatch("\u001c"));
        Assert.True(compiled[5].IsMatch("Smoke"));
    }

    [Test]
    public void RegexEnvironmentPreservesLiteralsCommentsAndScopedOptions()
    {
        string[] expected =
        [
            @"^[],]$", @"^[^],]$", @"^Label\ ", @"^Other\\", @"^X(?# [,( )$",
            "(?x)^A # ,[(\nB$", "(?x:hi)#", "^Y$", "(?x)(?-x)#", "^Z$",
            "^[a-z-[]b,c]]$", "^[a-z-[^],]]$", "^[-[,]$", "(?x)^A$ # note,^B$"
        ];
        using var guard = EnvironmentVariableGuard.Set("NEXTUNIT_TEST_NAME_REGEX", string.Join(" , ", expected));
        var patterns = TestFilterConfigurationLoader.GetRegexPatterns(null);
        Assert.Equal(expected, patterns.ToArray());
        var compiled = TestFilterConfigurationLoader.CompileRegexPatterns(patterns);
        Assert.True(compiled[0].IsMatch(","));
        Assert.False(compiled[1].IsMatch(","));
        Assert.True(compiled[2].IsMatch("Label "));
        Assert.True(compiled[5].IsMatch("AB"));
        Assert.True(compiled[10].IsMatch("a"));
        Assert.False(compiled[10].IsMatch("b"));
        Assert.True(compiled[12].IsMatch("["));
        Assert.False(compiled[13].IsMatch("B"));
    }

    [Test]
    public void ReportName_ReservesRoomForThePublicationClaim()
    {
        var name = new string('a', 246) + ".json";
        var option = NextUnitCommandLineOptionsProvider.JsonOption;
        var error = Assert.Throws<ArgumentException>(() =>
            ReportFile.GetPath(new ReportOptions(name), option, ".json"));
        Assert.Contains(".lock", error.Message);
        if (!OperatingSystem.IsWindows())
        {
            var wide = new string('\u3042', 82) + ".json";
            Assert.Throws<ArgumentException>(() => ReportFile.GetPath(new ReportOptions(wide), option, ".json"));
        }
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task InterruptedSession_PublishesIncompleteResultsAsync(bool close)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            var test = Case("Failure", () => throw new FormatException("bad input"));
            using var scope = new RegistryScope(new Registry { TestCases = [test] });
            using var framework = new NextUnitFramework(new NextUnitFrameworkCapabilities(), new ReportOptions(path));
            Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
            await framework.RunAsync(_session, new RecordingMessageBus(), CancellationToken.None, new NopFilter());
            if (close)
            {
                var cancelled = new CancellationToken(canceled: true);
                var exception = await Assert.ThrowsAsync<OperationCanceledException>(() =>
                    framework.CloseTestSessionAsync(cancelled));
                Assert.Equal(cancelled, exception.CancellationToken);
            }
            else
            {
                framework.Dispose();
            }

            using var report = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
            Assert.False(report.RootElement.GetProperty("completed").GetBoolean());
            Assert.Equal(System.Text.Json.JsonValueKind.Null, report.RootElement.GetProperty("sessionFailed").ValueKind);
            Assert.Equal("bad input", report.RootElement.GetProperty("failures")[0].GetProperty("message").GetString());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task SelectionList_CanceledDiscovery_DoesNotPublishOrFailTeardownAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            using var scope = new RegistryScope(new Registry { TestCases = [Case("Listed", () => { })] });
            using var framework = new NextUnitFramework(new NextUnitFrameworkCapabilities(), new ReportOptions(path, listing: true));
            Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
            var canceled = new CancellationToken(canceled: true);
            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                framework.DiscoverAsync(_session, new RecordingMessageBus(), canceled));
            Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
            Assert.False(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SelectionList_RequiresOneDiscoveryEvenIfSecondRequestIsCanceledAsync(bool startTwice)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            using var scope = new RegistryScope(new Registry { TestCases = [Case("Listed", () => { })] });
            using var framework = new NextUnitFramework(new NextUnitFrameworkCapabilities(), new ReportOptions(path, listing: true));
            Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
            if (startTwice)
            {
                await framework.DiscoverAsync(_session, new RecordingMessageBus(), CancellationToken.None);
                await Assert.ThrowsAsync<OperationCanceledException>(() =>
                    framework.DiscoverAsync(_session, new RecordingMessageBus(), new CancellationToken(canceled: true)));
            }

            var result = await framework.CloseTestSessionAsync(CancellationToken.None);
            Assert.False(result.IsSuccess);
            Assert.Contains("could not save the selection list", result.ErrorMessage!);
            Assert.False(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task SelectionList_PathClaimedDuringDiscovery_FailsWithoutOverwriteAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            using var scope = new RegistryScope(new Registry { TestCases = [Case("Listed", () => { })] });
            using var framework = new NextUnitFramework(new NextUnitFrameworkCapabilities(), new ReportOptions(path, listing: true));
            Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
            await framework.DiscoverAsync(_session, new RecordingMessageBus(), CancellationToken.None);
            File.WriteAllText(path, "other writer");
            var result = await framework.CloseTestSessionAsync(CancellationToken.None);
            Assert.False(result.IsSuccess);
            Assert.Contains("could not save the selection list", result.ErrorMessage!);
            Assert.Equal("other writer", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class FilterOptions(string[] uids, string? additional = null, string? report = null)
        : IServiceProvider, ICommandLineOptions
    {
        public object? GetService(Type serviceType) => serviceType == typeof(ICommandLineOptions) ? this : null;
        public bool IsOptionSet(string optionName) => optionName == "filter-uid" || optionName == additional
            || (report is not null && optionName == NextUnitCommandLineOptionsProvider.JsonOption);

        public bool TryGetOptionArgumentList(string optionName, out string[] arguments)
        {
            arguments = optionName == "filter-uid" ? uids
                : optionName == NextUnitCommandLineOptionsProvider.JsonOption && report is not null ? [report] : [];
            return IsOptionSet(optionName);
        }
    }

    private sealed class BatchOptions(params string[] uids) : IServiceProvider, ICommandLineOptions
    {
        public object? GetService(Type serviceType) => serviceType == typeof(ICommandLineOptions) ? this : null;

        public bool IsOptionSet(string optionName) => optionName == NextUnitCommandLineOptionsProvider.ReplayBatchOption;

        public bool TryGetOptionArgumentList(string optionName, out string[] arguments)
        {
            arguments = IsOptionSet(optionName) ? uids : [];
            return IsOptionSet(optionName);
        }
    }

    private sealed class ReportOptions(string path, bool listing = false) : IServiceProvider, ICommandLineOptions
    {
        public object? GetService(Type serviceType) => serviceType == typeof(ICommandLineOptions) ? this : null;

        public bool IsOptionSet(string optionName) => listing
            ? optionName is "list-tests" or NextUnitCommandLineOptionsProvider.ListJsonOption
            : optionName == NextUnitCommandLineOptionsProvider.JsonOption;

        public bool TryGetOptionArgumentList(string optionName, out string[] arguments)
        {
            arguments = IsOptionSet(optionName) ? [optionName == "list-tests" ? "json" : path] : [];
            return IsOptionSet(optionName);
        }
    }

    private sealed class Options(string[]? patterns, bool missingUid = false) : ICommandLineOptions
    {
        public bool IsOptionSet(string optionName) =>
            optionName == "filter-uid" && missingUid
            || optionName == NextUnitCommandLineOptionsProvider.TestNameRegexOption && patterns is not null;

        public bool TryGetOptionArgumentList(string optionName, out string[] arguments)
        {
            arguments = patterns ?? [];
            return !missingUid && IsOptionSet(optionName);
        }
    }

    private static TestCaseDescriptor Case(string id, Action action) =>
        TestCaseDescriptorBuilder.For<object>(id).Serial().WithMethod((_, _) =>
        {
            action();
            return Task.CompletedTask;
        }).Build();

    [Test]
    public async Task IndependentSessions_DisposeOnlyTheirOwnSourcesAsync()
    {
        var disposals = new List<int>();
        var created = 0;
        Source Create()
        {
            var id = ++created;
            return new Source(() => disposals.Add(id));
        }
        using var scope = new RegistryScope(SharedSourceRegistry(Create, static _ => [1]));
        using var first = FilterEnvironmentConstraint.CreateFramework();
        using var second = FilterEnvironmentConstraint.CreateFramework();
        Assert.True((await first.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
        Assert.True((await second.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
        Assert.Equal(2, created);
        Assert.True((await first.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
        first.Dispose();
        Assert.Equal(1, Assert.Single(disposals));
        Assert.True((await second.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
        Assert.Equal(new[] { 1, 2 }, disposals.ToArray());
    }

    [Test]
    public async Task AbandonedDiscovery_ReleasesSourcesOnlyAfterTheirLastUseAsync()
    {
        foreach (var pauseInFactory in new[] { true, false })
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var disposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var timeout = TimeSpan.FromSeconds(10);
            var calls = 0;
            void Pause()
            {
                entered.SetResult();
                resume.Task.WaitAsync(timeout).GetAwaiter().GetResult();
            }

            using var scope = new RegistryScope(SharedSourceRegistry(() =>
            {
                if (pauseInFactory)
                {
                    Pause();
                }
                return new Source(() =>
                {
                    Interlocked.Increment(ref calls);
                    disposed.TrySetResult();
                });
            }, _ =>
            {
                if (!pauseInFactory)
                {
                    Pause();
                }
                return [1];
            }));
            using var framework = FilterEnvironmentConstraint.CreateFramework();
            using var cts = new CancellationTokenSource();
            var request = Task.Run(() => framework.CreateTestSessionAsync(cts.Token));
            try
            {
                await entered.Task.WaitAsync(timeout);
                cts.Cancel();
                await Assert.ThrowsAsync<OperationCanceledException>(() => request.WaitAsync(timeout));
                framework.Dispose();
                Assert.False(disposed.Task.IsCompleted);
            }
            finally
            {
                resume.TrySetResult();
            }
            await disposed.Task.WaitAsync(timeout);
            Assert.Equal(1, calls);
        }
    }

    [Test]
    public async Task AlreadyCancelledRequests_DoNotReadOrPublishEvenWhenCachedAsync()
    {
        var created = 0;
        using var scope = new RegistryScope(SharedSourceRegistry(() =>
        {
            created++;
            return new Source(() => { });
        }, static _ => [1]));
        using var framework = FilterEnvironmentConstraint.CreateFramework();
        var cancelled = new CancellationToken(true);
        var bus = new RecordingMessageBus();
        await Assert.ThrowsAsync<OperationCanceledException>(() => framework.DiscoverAsync(_session, bus, cancelled));
        Assert.Equal(0, created);
        Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
        await Assert.ThrowsAsync<OperationCanceledException>(() => framework.CreateTestSessionAsync(cancelled));
        await Assert.ThrowsAsync<OperationCanceledException>(() => framework.DiscoverAsync(_session, bus, cancelled));
        Assert.Empty(bus.TestNodeUpdates);
    }

    [Test]
    public async Task DiscoveryRetry_CanCancelWhileFailedSourceIsDisposingAsync()
    {
        var timeout = TimeSpan.FromSeconds(10);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        using var scope = new RegistryScope(SharedSourceRegistry(
            () => new BlockingCleanup(started, resume),
            _ => ++reads == 1 ? throw new InvalidOperationException("Failed read") : [1]));
        using var framework = FilterEnvironmentConstraint.CreateFramework();
        var bus = new RecordingMessageBus();
        await Assert.ThrowsAsync<InvalidOperationException>(() => framework.DiscoverAsync(_session, bus, default));

        using var cancellation = new CancellationTokenSource();
        var retry = framework.DiscoverAsync(_session, bus, cancellation.Token);
        var other = framework.DiscoverAsync(_session, bus, default);
        using var replacement = new RegistryScope(new Registry());
        try
        {
            await started.Task.WaitAsync(timeout);
            cancellation.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() => retry.WaitAsync(timeout));
            Assert.Equal(1, reads);
        }
        finally
        {
            resume.TrySetResult();
        }
        await other.WaitAsync(timeout);
        Assert.Equal(1, bus.TestNodeUpdates.Count);
    }

    private sealed class BlockingCleanup(TaskCompletionSource started, TaskCompletionSource resume) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            started.TrySetResult();
            return new ValueTask(resume.Task);
        }
    }

    [Test]
    public async Task CancelledSetup_CanRetryWithoutStartingLaterHooksAsync()
    {
        using var run = new CancellationTokenSource();
        var first = 0;
        var second = 0;
        var after = 0;
        using var scope = new RegistryScope(new Registry
        {
            TestCases = [Case("Case", () => { })],
            GlobalBeforeSessionMethods =
            [
                (_, _) => { first++; run.Cancel(); return Task.CompletedTask; },
                (_, _) => { second++; return Task.CompletedTask; }
            ],
            GlobalAfterSessionMethods = [(_, _) => { after++; return Task.CompletedTask; }]
        });
        using var framework = FilterEnvironmentConstraint.CreateFramework();
        await Assert.ThrowsAsync<OperationCanceledException>(() => framework.CreateTestSessionAsync(run.Token));
        Assert.Equal(0, second);
        Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
        Assert.Equal(2, first);
        Assert.Equal(1, second);
        Assert.Equal(1, after);
        Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
        Assert.Equal(2, after);
    }

    [Test]
    public async Task LastErrorPublication_CanCancelRunAsync()
    {
        foreach (var missing in new[] { true, false })
        {
            using var run = new CancellationTokenSource();
            using var scope = new RegistryScope(new Registry
            {
                TestCases = [new TestCaseDescriptor
                {
                    Id = new("Suite.Dependent"),
                    Dependencies = missing ? [new("Absent")] : [],
                    DependencyInfos = missing ? [new() { DependsOnId = new("Absent") }] : [],
                    TestMethod = static (_, _) => Task.CompletedTask
                }],
                GlobalBeforeSessionMethods = missing ? [] : [(_, _) => throw new InvalidOperationException("setup")]
            });
            using var framework = FilterEnvironmentConstraint.CreateFramework();
            Assert.Equal(missing, (await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                framework.RunAsync(_session, new CancellingBus(run), run.Token, new NopFilter()));
            Assert.True(run.IsCancellationRequested);
        }
    }

    private sealed class CancellingBus(CancellationTokenSource run) : IMessageBus
    {
        public Task PublishAsync(IDataProducer producer, IData data)
        {
            run.Cancel();
            return Task.CompletedTask;
        }
    }

    [Test]
    public async Task AbandonedDiscovery_DoesNotBlockOnCallbacksOrInvalidateProviderTokenAsync()
    {
        var timeout = TimeSpan.FromSeconds(10);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var callback = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumeRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<int[]> ReadAsync(CancellationToken token)
        {
            using var registration = token.Register(() =>
            {
                callback.TrySetResult();
                resume.Task.WaitAsync(timeout).GetAwaiter().GetResult();
            });
            entered.SetResult();
            await resumeRead.Task.WaitAsync(timeout);
            try
            {
                result.SetResult(token.WaitHandle.WaitOne(0));
            }
            catch (Exception ex)
            {
                result.SetException(ex);
            }
            return [1];
        }

        using var scope = new RegistryScope(new Registry
        {
            TestDataDescriptors = [new TestDataDescriptor
            {
                BaseId = "Suite.Case",
                MethodName = "Case",
                DataSourceName = "Rows",
                AsyncDataSourceProvider = ct => AsyncDataSourceAdapter.FromTaskAsync(ReadAsync(ct), ct),
                TestMethodWithArguments = static (_, _, _) => Task.CompletedTask
            }]
        });
        using var framework = FilterEnvironmentConstraint.CreateFramework();
        using var run = new CancellationTokenSource();
        var request = framework.DiscoverAsync(_session, new RecordingMessageBus(), run.Token);
        await entered.Task.WaitAsync(timeout);
        var cancel = run.CancelAsync();
        try
        {
            await callback.Task.WaitAsync(timeout);
            await Assert.ThrowsAsync<OperationCanceledException>(() => request.WaitAsync(timeout));
        }
        finally
        {
            resume.TrySetResult();
            resumeRead.TrySetResult();
        }
        await cancel.WaitAsync(timeout);
        Assert.True(await result.Task.WaitAsync(timeout));
    }

    private static Registry SharedSourceRegistry(DataSourceProviderDelegate factory, Func<object, IEnumerable<object?>> read) =>
        new()
        {
            ClassDataSourceDescriptors = [new ClassDataSourceDescriptor
            {
                BaseId = "Tests.Shared",
                MethodName = "Shared",
                SharedType = SharedType.PerSession,
                DataSourceTypes = [typeof(Source)],
                DataSourceFactories = [factory],
                DataSourceRowReaders = [value => read(value)],
                TestMethodWithArguments = static (_, _, _) => Task.CompletedTask
            }]
        };

    private sealed class Source(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }

    private sealed class RegistryScope : IDisposable
    {
        private readonly IGeneratedTestRegistry _original = GeneratedTestRegistryStore.Current!;

        public RegistryScope(Registry registry) => GeneratedTestRegistryStore.Register(registry);

        public void Dispose() => GeneratedTestRegistryStore.Register(_original);
    }

    private sealed class Registry : IGeneratedTestRegistry
    {
        public IReadOnlyList<TestCaseDescriptor> TestCases { get; init; } = [];
        public IReadOnlyList<TestDataDescriptor> TestDataDescriptors { get; init; } = [];
        public IReadOnlyList<ClassDataSourceDescriptor> ClassDataSourceDescriptors { get; init; } = [];
        public IReadOnlyList<CombinedDataSourceDescriptor> CombinedDataSourceDescriptors => [];
        public LifecycleMethodDelegate[] GlobalBeforeAssemblyMethods { get; init; } = [];
        public LifecycleMethodDelegate[] GlobalAfterAssemblyMethods { get; init; } = [];
        public LifecycleMethodDelegate[] GlobalBeforeSessionMethods { get; init; } = [];
        public LifecycleMethodDelegate[] GlobalAfterSessionMethods { get; init; } = [];
    }
}
