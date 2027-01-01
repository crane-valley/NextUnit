using System.Reflection;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Requests;
using Microsoft.Testing.Platform.TestHost;
using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

[NotInParallel(FilterEnvironmentConstraint.Key)]
public sealed class DynamicDataFilteringIntegrationTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task FailedRows_ExposeTheSelectableUidAsync(bool deferred)
    {
        var original = GeneratedTestRegistryStore.Current!;
        var executions = 0;
        var descriptor = new TestDataDescriptor
        {
            BaseId = "Probe.Rows",
            DisplayName = "Rows",
            TestClass = typeof(ProbeTarget),
            MethodName = nameof(ProbeTarget.DangerousRows),
            DataSourceName = "Source",
            ParameterTypes = [typeof(int)],
            DeferredEnumeration = deferred,
            RepeatCount = 2,
            TestClassFactory = static (_, _) => new ProbeTarget(),
            TestMethodWithArguments = (_, _, _) =>
            {
                Interlocked.Increment(ref executions);
                throw new AssertionFailedException("unexpected row");
            },
            DataSourceProvider = static () => new[] { new TestDataRow<int>(1) }
        };

        try
        {
            GeneratedTestRegistryStore.Register(new ProbeRegistry(descriptor));
            using var framework = FilterEnvironmentConstraint.CreateFramework();
            var session = new SessionUid("row-ids");
            var discovery = new RecordingMessageBus();
            await framework.DiscoverAsync(session, discovery, CancellationToken.None);
            var ids = discovery.TestNodeUpdates.Select(node => node.TestNode.Uid).ToArray();
            Assert.Equal(deferred ? 1 : 2, ids.Length);

            var bus = new RecordingMessageBus();
            await framework.RunAsync(session, bus, CancellationToken.None, new TestNodeUidListFilter(ids));
            Assert.Equal(2, executions);
            var updates = bus.TestNodeUpdates;
            Assert.Equal(2, updates.Count);
            Assert.NotEqual(updates[0].TestNode.Uid.Value, updates[1].TestNode.Uid.Value);
            foreach (var update in updates)
            {
                var node = update.TestNode;
                var failure = Assert.Single(node.Properties.OfType<FailedTestNodeStateProperty>());
                var hint = deferred ? $"Deferred group UID (all rows): {ids[0].Value}" : $"Test UID: {node.Uid.Value}";
                var warning = deferred ? "" : TestSelection.PositionAdvice + Environment.NewLine;
                Assert.Equal($"unexpected row{Environment.NewLine}{warning}{hint}", failure.Explanation);
                Assert.Equal(!deferred, ids.Contains(node.Uid));
            }
        }
        finally
        {
            GeneratedTestRegistryStore.Register(original);
        }
    }

    [Test]
    public void Replay_RejectsNonUniqueSkippedAndUnstableTargets()
    {
        const string uid = "Probe.Check";
        var plain = new TestCaseDescriptor
        {
            Id = new TestCaseId(uid),
            DisplayName = "same",
            TestClass = typeof(ProbeTarget),
            TestMethod = static (_, _) => Task.CompletedTask
        };
        Assert.Same(plain, TestSelection.RequireReplay([plain], uid));
        Assert.Throws<InvalidOperationException>(() => TestSelection.RequireReplay([plain, plain], uid));
        var skipped = Assert.Throws<InvalidOperationException>(() =>
            TestSelection.RequireReplay([plain.WithSkipReason("skipped")], uid));
        Assert.Contains("statically skipped", skipped.Message);
        var unavailable = new TestCaseDescriptor { Id = new TestCaseId(uid) };
        var missing = Assert.Throws<InvalidOperationException>(() => TestSelection.RequireReplay([unavailable], uid));
        Assert.Contains("no test invoker", missing.Message);
        Assert.Throws<InvalidOperationException>(() => TestSelection.RequireReplay([plain], "probe.check"));

        var source = new TestDataDescriptor
        {
            BaseId = uid,
            DisplayName = "same",
            TestClass = typeof(ProbeTarget),
            MethodName = nameof(ProbeTarget.DangerousRows),
            DataSourceName = "Source",
            ParameterTypes = [typeof(int)],
            DeferredEnumeration = true,
            DataSourceProvider = static () => throw new InvalidOperationException("Do not expand")
        };
        var group = TestDataExpander.ExpandSingle(source).Single();
        Assert.Throws<InvalidOperationException>(() => TestSelection.RequireReplay([group], group.Id.Value));
        TestSelection.CheckPositions([group], [group.Id.Value], guard: true);
    }

    [Test]
    public async Task Replay_AsyncRowsDistinguishKeysFromPositionsAsync()
    {
        static async IAsyncEnumerable<object?> Rows()
        {
            await Task.Yield();
            yield return new TestDataRow<int>(1) { Key = "1" };
            yield return new TestDataRow<int>(2);
        }

        var source = new TestDataDescriptor
        {
            BaseId = "Probe.Check",
            DisplayName = "same",
            TestClass = typeof(ProbeTarget),
            MethodName = nameof(ProbeTarget.DangerousRows),
            DataSourceName = "Source",
            ParameterTypes = [typeof(int)],
            RepeatCount = 1,
            AsyncDataSourceProvider = _ => Rows(),
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask
        };
        var cases = await TestDataExpander.ExpandAsync([source], CancellationToken.None);
        Assert.Equal(2, cases.Count);
        Assert.Same(cases[0], TestSelection.RequireReplay(cases, cases[0].Id.Value));
        Assert.True(cases[0].WithSkipReason("skipped").IsKeyedRow);
        Assert.False(cases[1].IsKeyedRow);
        Assert.Throws<InvalidOperationException>(() => TestSelection.RequireReplay(cases, cases[1].Id.Value));
        TestSelection.CheckPositions(cases, [cases[0].Id.Value], guard: true);
        var blocked = Assert.Throws<InvalidOperationException>(() =>
            TestSelection.CheckPositions(cases, [cases[0].Id.Value, cases[1].Id.Value], guard: true));
        Assert.Contains("--nextunit-allow-positional", blocked.Message);
        Assert.Contains(cases[1].Id.Value, blocked.Message);
        Assert.False(blocked.Message.Contains(cases[0].Id.Value, StringComparison.Ordinal));
    }

    [Test]
    public void PositionalGuard_BoundsTheMessageAndRejectsUnprintableSelectors()
    {
        static TestCaseDescriptor Row(string uid) => new()
        {
            Id = new TestCaseId(uid),
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask
        };

        var rows = new[] { Row("bad\nuid"), Row(new string('x', 512)), Row("Row[2]"), Row("Row[3]") };
        var blocked = Assert.Throws<InvalidOperationException>(() =>
            TestSelection.CheckPositions(rows, rows.Select(t => t.Id.Value).ToHashSet(StringComparer.Ordinal), guard: true));
        Assert.Contains("(UID omitted), (UID omitted), Row[2] (+1 more)", blocked.Message);
        Assert.False(blocked.Message.Contains("bad", StringComparison.Ordinal));
        Assert.False(blocked.Message.Contains("Row[3]", StringComparison.Ordinal));
    }

    [Test]
    public async Task DeferredReplay_DuplicateKeysFailEachExpansionAsync()
    {
        static async IAsyncEnumerable<object?> Rows()
        {
            yield return new TestDataRow<int>(1) { Key = "parcel" };
            await Task.Yield();
            yield return new TestDataRow<int>(2) { Key = "parcel" };
        }

        var source = new TestDataDescriptor
        {
            BaseId = "Probe.Check",
            DisplayName = "same",
            TestClass = typeof(ProbeTarget),
            MethodName = nameof(ProbeTarget.DangerousRows),
            DataSourceName = "Source",
            DeferredEnumeration = true,
            ParameterTypes = [typeof(int)],
            AsyncDataSourceProvider = _ => Rows(),
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask
        };
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await TestDataExpander.ExpandDeferredAsync(source, CancellationToken.None));
        Assert.Contains("Duplicate test data key", failure.Message);
    }

    [Test]
    public void Replay_PrunesOnlyProvidersOutsideTheExactDeclarationAndSource()
    {
        var source = new TestDataDescriptor
        {
            BaseId = "Probe.Line",
            DisplayName = "same",
            MethodName = "Line",
            TestClass = typeof(ProbeTarget),
            DataSourceType = typeof(string),
            DataSourceName = "Rows"
        };
        const string uid = "Probe.Line:System.String.Rows[key-X]#1";
        Assert.True(TestSelection.CanProvide(null, source));
        Assert.True(TestSelection.CanProvide(uid, source));
        Assert.False(TestSelection.CanProvide(uid, "Probe.Lin"));
        Assert.False(TestSelection.CanProvide(uid, "Probe.line"));
        Assert.False(TestSelection.CanProvide("Probe.Line", source));
        Assert.False(TestSelection.CanProvide("Probe.Lines:System.String.Rows[0]", source));
        Assert.False(TestSelection.CanProvide("Probe.Line:System.String.Rows2[0]", source));
        Assert.False(TestSelection.CanProvide("Probe.Line:Other.Rows[0]", source));
        Assert.False(TestSelection.CanProvide("Probe.Line:System.String.Rows", source));

        var neighbors = new[] { "Probe.Lines:System.String.Rows[0]", "Probe.Line:Other.Rows[0]", "A.B:C", "Probe.Line" };
        Assert.False(new ReplayBatch(neighbors).CanProvide(source.BaseId, source, TestSelection.CanProvide));
        Assert.True(new ReplayBatch([uid, .. neighbors]).CanProvide(source.BaseId, source, TestSelection.CanProvide));
    }

    [Test]
    public void Replay_RejectsStaleSourcesEvenWhenTheDeclarationIsUnchanged()
    {
        var classes = new ClassDataSourceDescriptor { BaseId = "Probe.Line", DataSourceTypes = [typeof(string), typeof(int)] };
        var combined = new CombinedDataSourceDescriptor { BaseId = "Probe.Line" };
        var group = new TestDataDescriptor
        {
            BaseId = "Probe.Line",
            TestClass = typeof(string),
            DataSourceName = "Rows",
            DeferredEnumeration = true,
            RepeatCount = 2
        };

        const string row = "Probe.Line:ClassData:String+Int32[key-X]#0";
        const string product = "Probe.Line:Combined[0]#1";
        const string deferred = "Probe.Line:System.String.Rows";
        Assert.True(TestSelection.CanProvide(row, classes));
        Assert.False(TestSelection.CanProvide("Probe.Line:ClassData:String[key-X]", classes));
        Assert.False(TestSelection.CanProvide(product, classes));
        Assert.True(TestSelection.CanProvide(product, combined));
        Assert.False(TestSelection.CanProvide(row, combined));
        Assert.False(TestSelection.CanProvide(deferred, combined));
        Assert.True(TestSelection.CanProvide(deferred, group));
        Assert.False(TestSelection.CanProvide(deferred + "[0]#1", group));
    }

    [Test]
    [Arguments(false, false, null, null, 6)]
    [Arguments(false, true, null, null, 6)]
    [Arguments(true, false, null, null, 1)]
    [Arguments(true, true, null, null, 2)]
    [Arguments(true, false, "row*6*", null, 6)]
    [Arguments(true, true, "row*", null, 6)]
    [Arguments(true, false, null, "^row.*value-6", 6)]
    [Arguments(true, true, null, "^row.*value-(2|6)", 6)]
    public async Task Replay_OnlyOmitsUserFormattingByRequestAsync(
        bool optIn, bool batch, string? pattern, string? regex, int expectedFormats)
    {
        var original = GeneratedTestRegistryStore.Current!;
        const string option = "NextUnit.SkipUnselectedRowFormatting";
        AppContext.TryGetSwitch(option, out var previous);
        var formats = 0;
        var closed = false;
        var calls = 0;

        async IAsyncEnumerable<object?> Rows()
        {
            try
            {
                yield return new TestDataRow<CountingArgument>(new(() => ++formats)) { Key = "first" };
                await Task.Yield();
                yield return new TestDataRow<CountingArgument>(new(() => ++formats)) { Key = "last" };
            }
            finally
            {
                closed = true;
            }
        }

        var source = new TestDataDescriptor
        {
            BaseId = "Probe.Rows",
            TestClass = typeof(ProbeTarget),
            MethodName = "row",
            DataSourceName = "Rows",
            ParameterTypes = [typeof(CountingArgument)],
            RepeatCount = 3,
            AsyncDataSourceProvider = _ => Rows(),
            TestClassFactory = static (_, _) => new ProbeTarget(),
            TestMethodWithArguments = (_, _, _) =>
            {
                Interlocked.Increment(ref calls);
                return Task.CompletedTask;
            }
        };
        var prefix = TestDataExpander.BuildRowIdPrefix(source);
        var last = prefix + "[key-last]#2";
        string[] uids = batch ? [last, prefix + "[key-first]#1"] : [last];
        try
        {
            AppContext.SetSwitch(option, optIn);
            GeneratedTestRegistryStore.Register(new ProbeRegistry(source));
            using var framework = FilterEnvironmentConstraint.CreateFramework(
                namePattern: pattern, nameRegex: regex, services: new ReplayOptions(batch, uids));
            var opened = await framework.CreateTestSessionAsync(CancellationToken.None);
            Assert.True(opened.IsSuccess, opened.ErrorMessage);
            Assert.True(closed);
            Assert.Equal(expectedFormats, formats);
            var bus = new RecordingMessageBus();
            await framework.RunAsync(new SessionUid("replay-rows"), bus, CancellationToken.None, new NopFilter());
            Assert.Equal(uids.Length, calls);
            Assert.Equal(uids.Order().ToArray(), bus.TestNodeUpdates.Select(update => update.TestNode.Uid.Value).Order().ToArray());
            Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
        }
        finally
        {
            GeneratedTestRegistryStore.Register(original);
            AppContext.SetSwitch(option, previous);
        }
    }

    [Test]
    [Arguments("request", 1)]
    [Arguments("filters", 1)]
    [Arguments("batch", 2)]
    [Arguments("old-version", 0)]
    [Arguments("duplicate", 0)]
    [Arguments("mixed-duplicate", 0)]
    public async Task References_ValidateTheEntireIndexAndLoadOnlyTheSelectionAsync(string mode, int expected)
    {
        var original = GeneratedTestRegistryStore.Current!;
        var closed = false;
        var reads = new List<string>();
        var bodies = 0;
        async ValueTask<TestDataValue<int>?> LoadAsync(string key, string version, CancellationToken token)
        {
            Assert.True(closed);
            reads.Add(key);
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            return new(key, version, key == "A" ? 1 : 2);
        }

        async IAsyncEnumerable<object?> IndexAsync()
        {
            try
            {
                yield return new TestDataReference<int>("A", "v1", LoadAsync, "first", categories: ["other"]);
                await Task.Yield();
                yield return new TestDataReference<int>("a", "v1", LoadAsync, "second", categories: ["fast"]);
                yield return new TestDataReference<int>("skip", "v1", LoadAsync, "second", categories: ["fast"], skipReason: "disabled");
                if (mode == "duplicate")
                {
                    yield return new TestDataReference<int>("A", "v2", LoadAsync);
                }
                if (mode == "mixed-duplicate")
                {
                    yield return new TestDataRow<int>(7) { Key = "A" };
                }
            }
            finally
            {
                closed = true;
            }
        }

        var source = new TestDataDescriptor
        {
            BaseId = "Probe.Rows",
            TestClass = typeof(ProbeTarget),
            MethodName = nameof(ProbeTarget.DangerousRows),
            DataSourceName = "Index",
            ParameterTypes = [typeof(int)],
            AsyncDataSourceProvider = _ => IndexAsync(),
            TestClassFactory = static (_, _) => new ProbeTarget(),
            TestMethodWithArguments = (_, args, _) =>
            {
                Assert.True((int)args[0]! == 2 || mode == "batch");
                Interlocked.Increment(ref bodies);
                return Task.CompletedTask;
            }
        };
        var prefix = TestDataExpander.BuildRowIdPrefix(source);
        var second = prefix + "[ref-a.v1]";
        IServiceProvider? options = mode switch
        {
            "request" or "filters" => null,
            "batch" => new ReplayOptions(true, [second, prefix + "[ref-A.v1]"]),
            "old-version" => new ReplayOptions(true, [second, prefix + "[ref-A.v0]"]),
            _ => new ReplayOptions(false, [second])
        };
        try
        {
            GeneratedTestRegistryStore.Register(new ProbeRegistry(source));
            using var framework = FilterEnvironmentConstraint.CreateFramework(
                includeCategory: mode == "filters" ? "fast" : null,
                namePattern: mode == "filters" ? "second" : null,
                services: options);
            var opened = await framework.CreateTestSessionAsync(CancellationToken.None);
            Assert.True(closed);
            Assert.Empty(reads);
            if (expected == 0)
            {
                Assert.False(opened.IsSuccess);
                Assert.Contains(mode == "old-version" ? "missing" : "Duplicate test data key", opened.ErrorMessage!);
                return;
            }
            Assert.True(opened.IsSuccess, opened.ErrorMessage);
            var session = new SessionUid("index");
            var discovery = new RecordingMessageBus();
            await framework.DiscoverAsync(session, discovery, default);
            Assert.Empty(reads);
            var uid = Assert.Single(discovery.TestNodeUpdates.Where(node => node.TestNode.Uid.Value == second)).TestNode.Uid;
            var bus = new RecordingMessageBus();
            await framework.RunAsync(session, bus, default, mode == "request" ? new TestNodeUidListFilter([uid]) : new NopFilter());
            Assert.Equal(expected, bodies);
            Assert.Equal(mode == "batch" ? new[] { "A", "a" } : ["a"], reads.Order(StringComparer.Ordinal).ToArray());
            Assert.Equal(expected, bus.TestNodeUpdates.Count(node => node.TestNode.Properties.OfType<PassedTestNodeStateProperty>().Any()));
            if (mode == "filters")
            {
                var skip = Assert.Single(bus.TestNodeUpdates.Where(node => node.TestNode.Uid.Value.EndsWith("[ref-skip.v1]", StringComparison.Ordinal)));
                Assert.Single(skip.TestNode.Properties.OfType<SkippedTestNodeStateProperty>());
            }
            Assert.True((await framework.CloseTestSessionAsync(CancellationToken.None)).IsSuccess);
        }
        finally
        {
            GeneratedTestRegistryStore.Register(original);
        }
    }

    private sealed class CountingArgument(Func<int> next)
    {
        public override string ToString() => $"value-{next()}";
    }

    private sealed class ReplayOptions(bool batch, string[] uids) : IServiceProvider, ICommandLineOptions
    {
        public object? GetService(Type serviceType) => serviceType == typeof(ICommandLineOptions) ? this : null;

        public bool IsOptionSet(string optionName) => optionName == (batch
            ? NextUnitCommandLineOptionsProvider.ReplayBatchOption : NextUnitCommandLineOptionsProvider.ReplayOption);

        public bool TryGetOptionArgumentList(string optionName, out string[] arguments)
        {
            arguments = IsOptionSet(optionName) ? uids : [];
            return IsOptionSet(optionName);
        }
    }

    [Test]
    public async Task UidRun_PreservesEagerProviderAndEarlierRowSideEffectsAsync()
    {
        var original = GeneratedTestRegistryStore.Current!;
        var state = 1;
        var observed = 0;

        IEnumerable<TestDataRow<ObservedArgument>> Rows()
        {
            yield return new(new ObservedArgument(0, () => state++));
            yield return new(new ObservedArgument(state, static () => { }));
        }

        TestDataDescriptor Source(string name, DataSourceProviderDelegate provider) => new()
        {
            BaseId = $"Probe.{name}",
            DisplayName = name,
            TestClass = typeof(ProbeTarget),
            MethodName = nameof(ProbeTarget.DangerousRows),
            DataSourceName = name,
            ParameterTypes = [typeof(ObservedArgument)],
            TestClassFactory = static (_, _) => new ProbeTarget(),
            TestMethodWithArguments = (_, arguments, _) =>
            {
                observed = ((ObservedArgument)arguments[0]!).Value;
                Assert.Equal(2, observed);
                return Task.CompletedTask;
            },
            DataSourceProvider = provider
        };

        var prepare = Source("Prepare", () =>
        {
            state = 2;
            return new[] { new TestDataRow<ObservedArgument>(new ObservedArgument(0, static () => { })) };
        });
        var selected = Source("Rows", () => Rows());
        try
        {
            GeneratedTestRegistryStore.Register(new ProbeRegistry(selected, before: prepare));
            using var framework = FilterEnvironmentConstraint.CreateFramework();
            var bus = new RecordingMessageBus();
            var uid = new TestNodeUid($"Probe.Rows:{typeof(ProbeTarget).FullName}.Rows[1]");
            await framework.RunAsync(new SessionUid("eager-side-effects"), bus, CancellationToken.None,
                new TestNodeUidListFilter([uid]));
            Assert.Equal(3, observed);
            var node = Assert.Single(bus.TestNodeUpdates).TestNode;
            Assert.Equal(uid, node.Uid);
            Assert.Single(node.Properties.OfType<FailedTestNodeStateProperty>());
        }
        finally
        {
            GeneratedTestRegistryStore.Register(original);
        }
    }

    private sealed class ObservedArgument(int value, Action onFormat)
    {
        public int Value { get; } = value;

        public override string ToString()
        {
            onFormat();
            return "row";
        }
    }

    [Test]
    public async Task UidRun_HandlesMissingPrerequisitesAndDeferredSelectionsAsync()
    {
        var original = GeneratedTestRegistryStore.Current!;
        var calls = 0;
        var descriptor = new TestDataDescriptor
        {
            BaseId = "Probe.Rows",
            DisplayName = "Rows",
            TestClass = typeof(ProbeTarget),
            MethodName = nameof(ProbeTarget.DangerousRows),
            DataSourceName = "Source",
            Parallel = new ParallelInfo { NotInParallel = true },
            ParameterTypes = [typeof(int)],
            DeferredEnumeration = true,
            TestClassFactory = static (_, _) => new ProbeTarget(),
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask,
            DataSourceProvider = () =>
            {
                calls++;
                return new[] { new TestDataRow<int>(1), new TestDataRow<int>(2) };
            }
        };
        static TestCaseDescriptor Consumer(string id) => new()
        {
            Id = new TestCaseId(id),
            DisplayName = id,
            Dependencies = [new TestCaseId("Probe.Missing")],
            DependencyInfos = [new DependencyInfo { DependsOnId = new TestCaseId("Probe.Missing") }],
            TestClass = typeof(ProbeTarget),
            TestClassFactory = static (_, _) => new ProbeTarget(),
            TestMethod = static (_, _) => Task.CompletedTask
        };

        try
        {
            var first = Consumer("Probe.First");
            var second = Consumer("Probe.Second");
            GeneratedTestRegistryStore.Register(new ProbeRegistry(descriptor, [first, second]));
            using var framework = FilterEnvironmentConstraint.CreateFramework();
            var session = new SessionUid("uid-run");
            var discovery = new RecordingMessageBus();
            await framework.DiscoverAsync(session, discovery, CancellationToken.None);
            var placeholder = discovery.TestNodeUpdates.Single(node =>
                node.TestNode.Uid.Value != first.Id.Value && node.TestNode.Uid.Value != second.Id.Value).TestNode.Uid;

            async Task<RecordingMessageBus> RunSelection(params TestNodeUid[] ids)
            {
                var bus = new RecordingMessageBus();
                await framework.RunAsync(session, bus, CancellationToken.None, new TestNodeUidListFilter(ids));
                return bus;
            }

            Assert.Empty((await RunSelection(new TestNodeUid("missing"))).TestNodeUpdates);
            var failure = Assert.Single((await RunSelection(new TestNodeUid(first.Id.Value))).TestNodeUpdates);
            Assert.Single(failure.TestNode.Properties.OfType<ErrorTestNodeStateProperty>());
            Assert.Equal(0, calls);
            var rows = await RunSelection(placeholder);
            Assert.Equal(2, rows.TestNodeUpdates.Count);
            Assert.Equal(1, calls);
            Assert.All(rows.TestNodeUpdates, node => Assert.Single(node.TestNode.Properties.OfType<PassedTestNodeStateProperty>()));
            var invalid = await RunSelection(placeholder, new TestNodeUid(first.Id.Value), new TestNodeUid(second.Id.Value));
            Assert.Equal(4, invalid.TestNodeUpdates.Count);
            foreach (var update in invalid.TestNodeUpdates)
            {
                if (update.TestNode.Uid.Value == first.Id.Value || update.TestNode.Uid.Value == second.Id.Value)
                {
                    Assert.Single(update.TestNode.Properties.OfType<ErrorTestNodeStateProperty>());
                }
                else
                {
                    Assert.Single(update.TestNode.Properties.OfType<SkippedTestNodeStateProperty>());
                }
            }
        }
        finally
        {
            GeneratedTestRegistryStore.Register(original);
        }
    }

    [Test]
    public Task IncludeCategory_EnumeratesUnselectedProviderAsync() =>
        VerifyAsync("Safe", null, null, false, false, 1, 0);

    [Test]
    public Task ExcludeCategory_DoesNotEnumerateProviderAsync() =>
        VerifyAsync(null, "Dangerous", null, false, false, 0, 0);

    [Test]
    public Task RowOnlyCategoryInclude_SelectsRowAsync() =>
        VerifyAsync("Safe", null, null, true, false, 1, 1);

    [Test]
    public Task NameIncludeOrCategoryInclude_SelectsRowAsync() =>
        VerifyAsync("Safe", null, "Dangerous*", false, false, 1, 1);

    [Test]
    public Task DeferredUnselectedSource_DoesNotEnumerateProviderAsync() =>
        VerifyAsync("Safe", null, null, false, true, 0, 0);

    [Test]
    public Task ClassInclude_SelectsRowAsync() =>
        VerifyAsync(null, null, null, false, false, 1, 1, "ProbeTarget");

    [Test]
    public Task OtherClassInclude_DoesNotEnumerateProviderAsync() =>
        VerifyAsync(null, null, null, false, false, 0, 0, "OtherTests");

    [Test]
    public Task OtherClassIncludeOrRowCategory_SelectsRowAsync() =>
        VerifyAsync("Safe", null, null, true, false, 1, 1, "OtherTests");

    private static async Task VerifyAsync(
        string? includeCategory,
        string? excludeCategory,
        string? namePattern,
        bool rowHasIncludedCategory,
        bool deferred,
        int expectedProviderCalls,
        int expectedBodyCalls,
        string? classPattern = null)
    {
        var originalRegistry = GeneratedTestRegistryStore.Current;
        Assert.NotNull(originalRegistry);
        var providerCalls = 0;
        var bodyCalls = 0;
        var descriptor = new TestDataDescriptor
        {
            BaseId = "SecurityProbe.DangerousRows",
            DisplayName = "DangerousRows",
            TestClass = typeof(ProbeTarget),
            MethodName = nameof(ProbeTarget.DangerousRows),
            DataSourceName = "CounterOnlyRows",
            ParameterTypes = [typeof(int)],
            Categories = ["Dangerous"],
            DeferredEnumeration = deferred,
            TestClassFactory = static (_, _) => new ProbeTarget(),
            TestMethodWithArguments = (_, _, _) =>
            {
                Interlocked.Increment(ref bodyCalls);
                return Task.CompletedTask;
            },
            DataSourceProvider = () =>
            {
                Interlocked.Increment(ref providerCalls);
                return new[]
                {
                    new TestDataRow<int>(1, categories: rowHasIncludedCategory ? ["Safe"] : [])
                };
            }
        };

        try
        {
            GeneratedTestRegistryStore.Register(new ProbeRegistry(descriptor));
            using var framework = FilterEnvironmentConstraint.CreateFramework(
                includeCategory: includeCategory, excludeCategory: excludeCategory, namePattern: namePattern, classPattern: classPattern);
            var messageBus = new RecordingMessageBus();
            await framework.DiscoverAsync(new SessionUid("security-high-probe"), messageBus, CancellationToken.None);

            Assert.Equal(expectedProviderCalls, providerCalls);
            Assert.Equal(0, bodyCalls);
            Assert.Equal(expectedBodyCalls, messageBus.TestNodeUpdates.Count);

            // Read discovery's cached selection rather than duplicating its filtering in the probe.
            var getTestCases = typeof(NextUnitFramework).GetMethod(
                "GetTestCasesAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var selected = await (Task<IReadOnlyList<TestCaseDescriptor>>)getTestCases.Invoke(
                framework, [CancellationToken.None])!;
            var sink = new RecordingSink();
            await new TestExecutionEngine().RunAsync(selected, sink, CancellationToken.None);

            Assert.Equal(expectedProviderCalls, providerCalls);
            Assert.Equal(expectedBodyCalls, bodyCalls);
            Assert.Equal(expectedBodyCalls, sink.Passed.Count);
            Assert.Empty(sink.Errors);
            Assert.Empty(sink.Failed);
            Console.WriteLine($"Security probe: provider calls={providerCalls}, test body calls={bodyCalls}, discovered rows={messageBus.TestNodeUpdates.Count}");
        }
        finally
        {
            GeneratedTestRegistryStore.Register(originalRegistry!);
        }
    }

    private sealed class ProbeTarget
    {
        public void DangerousRows(int value)
        {
        }
    }

    private sealed class ProbeRegistry(
        TestDataDescriptor descriptor,
        TestCaseDescriptor[]? cases = null,
        TestDataDescriptor? before = null) : IGeneratedTestRegistry
    {
        public IReadOnlyList<TestCaseDescriptor> TestCases => cases ?? [];
        public IReadOnlyList<TestDataDescriptor> TestDataDescriptors =>
            before is null ? [descriptor] : [before, descriptor];
        public IReadOnlyList<ClassDataSourceDescriptor> ClassDataSourceDescriptors => [];
        public IReadOnlyList<CombinedDataSourceDescriptor> CombinedDataSourceDescriptors => [];
        public LifecycleMethodDelegate[] GlobalBeforeAssemblyMethods => [];
        public LifecycleMethodDelegate[] GlobalAfterAssemblyMethods => [];
        public LifecycleMethodDelegate[] GlobalBeforeSessionMethods => [];
        public LifecycleMethodDelegate[] GlobalAfterSessionMethods => [];
    }
}
