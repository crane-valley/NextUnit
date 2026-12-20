using Microsoft.Testing.Platform.Extensions.Messages;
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
    public async Task FailedSessionSetup_BlocksSelectedBodiesUntilSuccessfulRetryAsync()
    {
        var attempts = 0;
        var runs = 0;
        var closed = 0;
        var registry = new Registry
        {
            TestCases = [Case("First", () => runs++), Case("Second", () => runs++)],
            GlobalBeforeSessionMethods = [(_, _) => ++attempts == 1 ? throw new InvalidOperationException("session failed") : Task.CompletedTask],
            GlobalAfterSessionMethods = [(_, _) => { closed++; return Task.CompletedTask; }]
        };
        using var scope = new RegistryScope(registry);
        using var framework = new NextUnitFramework(null!, new NullServiceProvider());
        var filter = new TestNodeUidListFilter([new TestNodeUid("First")]);
        Assert.False((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
        var bus = new RecordingMessageBus();
        await framework.RunAsync(_session, bus, CancellationToken.None, filter);
        var node = Assert.Single(bus.TestNodeUpdates).TestNode;
        Assert.Equal("First", node.Uid.Value);
        Assert.Equal("session failed", Assert.Single(node.Properties.OfType<ErrorTestNodeStateProperty>()).Exception!.Message);
        Assert.Equal(0, runs);

        Assert.True((await framework.CreateTestSessionAsync(CancellationToken.None)).IsSuccess);
        await framework.RunAsync(_session, bus, CancellationToken.None, filter);
        Assert.Equal(1, runs);
        Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
        Assert.Equal(1, closed);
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
        using var framework = new NextUnitFramework(null!, new NullServiceProvider());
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
        using var framework = new NextUnitFramework(null!, new NullServiceProvider());
        var result = await framework.CreateTestSessionAsync(CancellationToken.None);
        Assert.False(result.IsSuccess);
        Assert.Contains("enumeration failed", result.ErrorMessage!);
        var bus = new RecordingMessageBus();
        await framework.DiscoverAsync(_session, bus, CancellationToken.None);
        await framework.RunAsync(_session, bus, CancellationToken.None, new NopFilter());
        Assert.Empty(bus.TestNodeUpdates);
        Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
        Assert.Equal(1, reads);
        Assert.Equal(1, disposals);
    }

    [Test]
    public async Task AssertionFailure_PublishesExceptionOutputAndArtifactAsync()
    {
        var path = typeof(FrameworkFailureTests).Assembly.Location;
        var test = Case("Failed", () =>
        {
            TestContext.Current!.Output.WriteLine("captured");
            TestContext.Current.AttachArtifact(path, "binary");
            Assert.True(false);
        });
        using var scope = new RegistryScope(new Registry { TestCases = [test] });
        using var framework = new NextUnitFramework(null!, new NullServiceProvider());
        var bus = new RecordingMessageBus();
        await framework.RunAsync(_session, bus, CancellationToken.None, new NopFilter());
        var properties = Assert.Single(bus.TestNodeUpdates).TestNode.Properties;
        var failure = Assert.Single(properties.OfType<FailedTestNodeStateProperty>());
        Assert.True(failure.Exception is AssertionFailedException);
        Assert.Contains(nameof(FrameworkFailureTests), failure.Exception!.StackTrace!);
        Assert.Contains("captured", Assert.Single(properties.OfType<StandardOutputProperty>()).StandardOutput);
        var artifact = Assert.Single(properties.OfType<FileArtifactProperty>());
        Assert.Equal(path, artifact.FileInfo.FullName);
        Assert.Equal("binary", artifact.Description);
        Assert.Equal(3, properties.OfType<TestMetadataProperty>().Count());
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

    private static TestCaseDescriptor Case(string id, Action action) =>
        TestCaseDescriptorBuilder.For<object>(id).Serial().WithMethod((_, _) =>
        {
            action();
            return Task.CompletedTask;
        }).Build();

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
