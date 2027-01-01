using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

public sealed class ParallelSchedulerTests
{
    [Test]
    public async Task IndependentPlan_ReusesTheOwnedSelectionAndNeedsNoTrackerAsync()
    {
        var tests = CreateTests(10_000, parallelLimit: 5);
        var plan = ParallelScheduler.Plan(tests, null, default);
        Assert.Null(plan.Tracker);
        var batch = Assert.Single(await CollectBatchesAsync(plan.Batches));
        Assert.Same(tests, batch.Tests);
        Assert.Equal(5, batch.MaxDegreeOfParallelism);

        var empty = ParallelScheduler.Plan([], null, default);
        Assert.Null(empty.Tracker);
        Assert.Empty(await CollectBatchesAsync(empty.Batches));
    }

    [Test]
    public async Task IndependentAndGraphPlans_PreserveGroupOrderAndSerialPrecedenceAsync()
    {
        static TestCaseDescriptor Named(string id, string name, int limit, int priority, bool serial = false) =>
            new()
            {
                Id = new TestCaseId(id),
                Priority = priority,
                Parallel = new ParallelInfo { ParallelGroup = name, ParallelLimit = limit, NotInParallel = serial }
            };

        var wider = Environment.ProcessorCount + 1;
        List<TestCaseDescriptor> tests =
        [
            Named("first", "z", 5, 1),
            Named("next", "a", 3, 9),
            Named("earlier", "z", 2, 2),
            Named("onlySerial", "z", 1, 10, serial: true),
            CreateTest("limited", parallelLimit: wider + 1),
            CreateTest("left", priority: 3, constraintKeys: ["a", "a"]),
            CreateTest("standalone", priority: 2, constraintKeys: ["A"]),
            CreateTest("right", priority: 3, constraintKeys: ["b", "c"]),
            CreateTest("bridge", priority: 1, constraintKeys: ["a", "b"]),
            CreateTest("other", priority: 2, parallelLimit: wider),
            CreateTest("tie", parallelLimit: wider + 1)
        ];

        var independent = ParallelScheduler.Plan(tests, null, default);
        Assert.Null(independent.Tracker);
        var graph = new ParallelScheduler(DependencyGraph.Build(tests));
        foreach (var batches in new[] { independent.Batches, graph.GetExecutionBatchesAsync(default) })
        {
            var groups = await CollectBatchesAsync(batches);
            Assert.Equal(new[] { "earlier,first", "next", "onlySerial", "left,right,bridge,standalone", "other", "limited,tie" },
                groups.Select(batch => string.Join(",", batch.Tests.Select(test => test.Id.Value))).ToArray());
            Assert.Equal(new[] { 2, 3, 1, Environment.ProcessorCount, wider, wider + 1 }, groups.Select(batch => batch.MaxDegreeOfParallelism).ToArray());
            Assert.Equal("z", groups[0].ParallelGroup);
            Assert.Equal("a", groups[1].ParallelGroup);
            Assert.Null(groups[2].ParallelGroup);
            Assert.True(groups[2].IsSerial && !groups[3].IsSerial);
            Assert.Equal(new[] { "left,right,bridge", "standalone" }, Sequences(groups[3]));
        }
    }

    [Test]
    public async Task LinkedConstraints_PreserveEveryCaseAndFirstKeyOccurrenceAsync()
    {
        const int count = 20_000;
        var keys = Enumerable.Range(0, count + 1).Select(i => $"resource{i}").ToArray();
        var tests = Enumerable.Range(0, count)
            .Select(i => CreateTest($"test{i}", constraintKeys: [keys[i], keys[i + 1]]))
            .ToList();

        var plan = ParallelScheduler.Plan(tests, null, default);
        var batch = Assert.Single(await CollectBatchesAsync(plan.Batches));
        Assert.True(tests.SequenceEqual(Assert.Single(batch.Sequences!)));
        Assert.True(tests.SequenceEqual(batch.Tests));
    }

    [Test]
    public async Task Plan_PreservesDependenciesAndFailedSourceOutcomesAsync()
    {
        var missing = new TestCaseId("missing");
        var exact = new TestCaseDescriptor { Id = new TestCaseId("exact"), Dependencies = [missing] };
        Assert.Throws<MissingDependencyException>(() => ParallelScheduler.Plan([exact], null, default));

        var info = new TestCaseDescriptor
        {
            Id = new TestCaseId("info"),
            DependencyInfos = [new DependencyInfo { DependsOnId = missing }]
        };
        var incomplete = ParallelScheduler.Plan([info], null, default);
        Assert.NotNull(incomplete.Tracker);
        Assert.True(Assert.Single(await CollectBatchesAsync(incomplete.Batches)).HasUnresolvedDependencies);

        var failed = new HashSet<TestCaseId> { missing };
        var skipped = ParallelScheduler.Plan([info], failed, default);
        Assert.NotNull(skipped.Tracker);
        Assert.True(Assert.Single(await CollectBatchesAsync(skipped.Batches)).IsSkipBatch);
        Assert.NotNull(ParallelScheduler.Plan([CreateTest("other")], failed, default).Tracker);
    }

    [Test]
    public async Task IndependentPlan_ObservesCancellationBetweenBatchesAsync()
    {
        using var stop = new CancellationTokenSource();
        var plan = ParallelScheduler.Plan(
            [CreateTest("first", parallelLimit: 2), CreateTest("second", parallelLimit: 3)], null, stop.Token);
        await using var reader = plan.Batches.GetAsyncEnumerator();
        Assert.True(await reader.MoveNextAsync());
        Assert.Equal("first", Assert.Single(reader.Current.Tests).Id.Value);
        stop.Cancel();
        var error = await Assert.ThrowsAsync<OperationCanceledException>(() => reader.MoveNextAsync().AsTask());
        Assert.Equal(stop.Token, error.CancellationToken);
    }

    [Test]
    public async Task MethodDependencies_WaitForAllSelectedRowsAndPropagateNonPassingOutcomesAsync()
    {
        var prerequisite = new TestCaseId("Tests.Prepare");
        TestCaseDescriptor Consumer(string id, bool proceed) => new()
        {
            Id = new TestCaseId(id),
            TestClass = typeof(SampleTestClass),
            TestMethod = static (_, _) => Task.CompletedTask,
            Dependencies = [prerequisite],
            DependencyInfos = [new DependencyInfo { DependsOnId = prerequisite, ProceedOnFailure = proceed }]
        };

        foreach (var outcome in new[] { TestOutcome.Passed, TestOutcome.Failed, TestOutcome.Error, TestOutcome.Skipped })
        {
            var rows = new[]
            {
                CreateTest("Tests.Prepare"),
                CreateTest("Tests.Prepare[0]", parallelLimit: 2),
                CreateTest("Tests.Prepare[1]#0", notInParallel: true),
                CreateTest("Tests.Prepare[M2]"),
                CreateTest("Tests.Prepare#3"),
                CreateTest("Tests.Prepare:Tests.Data[0]")
            };
            var strict = Consumer("strict", false);
            var always = Consumer("always", true);
            var scheduler = new ParallelScheduler(DependencyGraph.Build([strict, always, .. rows]));
            var completed = 0;
            var released = 0;
            await foreach (var batch in scheduler.GetExecutionBatchesAsync(CancellationToken.None))
            {
                foreach (var test in batch.Tests)
                {
                    if (test.Id == strict.Id || test.Id == always.Id)
                    {
                        Assert.Equal(rows.Length, completed);
                        Assert.Equal(test.Id == strict.Id && outcome != TestOutcome.Passed, batch.IsSkipBatch);
                        released++;
                    }
                    else
                    {
                        scheduler.ReportOutcome(test.Id, test.Id.Value == "Tests.Prepare[1]#0" ? outcome : TestOutcome.Passed);
                        completed++;
                    }
                }
            }
            Assert.Equal(2, released);
        }

        Assert.Throws<InvalidOperationException>(() =>
            DependencyGraph.Build([Consumer("missing", false), CreateTest("Tests.PrepareOther[0]")]));
    }

    [Test]
    public async Task ParallelGroup_RespectsSerialAndKeyedConstraintsAsync()
    {
        static TestCaseDescriptor Make(string id, bool serial, params string[] keys) =>
            TestCaseDescriptorBuilder.For<SampleTestClass>(id)
                .WithParallel(new ParallelInfo
                {
                    ParallelGroup = "database",
                    ParallelLimit = 2,
                    NotInParallel = serial,
                    ConstraintKeys = keys
                }).Build();

        var tests = new[] { Make("one", true, "db"), Make("two", true, "db"), Make("three", true), Make("four", false), Make("five", false) };
        var batches = await CollectBatchesAsync(new ParallelScheduler(DependencyGraph.Build(tests)));
        Assert.Equal(5, batches.Sum(batch => batch.Tests.Count));
        var parallel = Assert.Single(batches.Where(batch => batch.ParallelGroup == "database"));
        Assert.Equal(new[] { "four", "five" }, parallel.Tests.Select(test => test.Id.Value).ToArray());
        Assert.Equal(2, parallel.MaxDegreeOfParallelism);
        var keyed = Assert.Single(batches.Where(batch => batch.Sequences is not null));
        Assert.Equal(new[] { "one,two" }, Sequences(keyed));
        var serial = Assert.Single(batches.Where(batch => batch.IsSerial));
        Assert.Equal("three", Assert.Single(serial.Tests).Id.Value);
        Assert.Equal(1, serial.MaxDegreeOfParallelism);
    }

    [Test]
    public async Task SameParallelLimit_UsesSingleWorkStealingBatchAsync()
    {
        var tests = CreateTests(10_000, parallelLimit: 20);
        var scheduler = new ParallelScheduler(DependencyGraph.Build(tests), maxDegreeOfParallelism: 20);

        var batches = await CollectBatchesAsync(scheduler);

        var batch = Assert.Single(batches);
        Assert.Equal(10_000, batch.Tests.Count);
        Assert.Equal(20, batch.MaxDegreeOfParallelism);
        Assert.False(batch.IsSerial);
    }

    [Test]
    public async Task GlobalSerialTests_UseSingleSerialBatchAsync()
    {
        var tests = CreateTests(1_000, notInParallel: true);
        var scheduler = new ParallelScheduler(DependencyGraph.Build(tests));

        var batches = await CollectBatchesAsync(scheduler);

        var batch = Assert.Single(batches);
        Assert.Equal(1_000, batch.Tests.Count);
        Assert.Equal(1, batch.MaxDegreeOfParallelism);
        Assert.True(batch.IsSerial);
    }

    [Test]
    public async Task ConstraintGroup_UsesSinglePriorityOrderedBatchAsync()
    {
        var tests = new[]
        {
            CreateTest("low", priority: -1, constraintKeys: ["database"]),
            CreateTest("high", priority: 10, constraintKeys: ["database"]),
            CreateTest("normal", priority: 0, constraintKeys: ["database"])
        };
        var scheduler = new ParallelScheduler(DependencyGraph.Build(tests));

        var batches = await CollectBatchesAsync(scheduler);

        Assert.Equal(new[] { "high,normal,low" }, Sequences(Assert.Single(batches)));
    }

    [Test]
    public async Task KeyedTests_ShareABatchWithTestsOfTheSameLimitAsync()
    {
        var tests = new[]
        {
            CreateTest("plain"),
            CreateTest("keyed", constraintKeys: ["a"]),
            CreateTest("limited", parallelLimit: 2),
            CreateTest("urgent", priority: 1),
            CreateTest("limitedKey", parallelLimit: 3, constraintKeys: ["b"]),
            CreateTest("tighterKey", parallelLimit: 2, constraintKeys: ["b"])
        };
        var batches = await CollectBatchesAsync(new ParallelScheduler(DependencyGraph.Build(tests), maxDegreeOfParallelism: 8));

        Assert.Equal(new[] { 8, 2 }, batches.Select(static batch => batch.MaxDegreeOfParallelism).ToArray());
        Assert.Equal(new[] { "urgent", "keyed", "plain" }, Sequences(batches[0]));
        Assert.Equal(new[] { "limitedKey,tighterKey", "limited" }, Sequences(batches[1]));
    }

    [Test]
    public async Task DependencyCompletion_IsLocalToEachTraversalAsync()
    {
        var first = CreateTest("Tests.Prepare[0]");
        var method = new TestCaseId("Tests.Prepare");
        var dependent = new TestCaseDescriptor
        {
            Id = new TestCaseId("Tests.Run"),
            Dependencies = [first.Id, method],
            DependencyInfos = [new() { DependsOnId = first.Id }, new() { DependsOnId = method }]
        };
        var graph = DependencyGraph.Build([dependent, first, CreateTest("Tests.Prepare[1]")]);

        for (var i = 0; i < 2; i++)
        {
            var batches = await CollectBatchesAsync(new ParallelScheduler(graph));
            Assert.Equal(2, batches.Count);
            Assert.Equal(2, batches[0].Tests.Count);
            Assert.Equal(dependent.Id, Assert.Single(batches[1].Tests).Id);
            Assert.False(batches[1].HasUnresolvedDependencies);
        }
    }

    [Test]
    public async Task SingleReadyNode_PropagatesFailureThroughExactRowDependenciesAsync()
    {
        var tests = new List<TestCaseDescriptor> { CreateTest("Tests.First[0]") };
        for (var i = 1; i <= 50; i++)
        {
            var id = tests[^1].Id;
            tests.Add(new TestCaseDescriptor
            {
                Id = new TestCaseId($"Tests.First[{i}]"),
                Dependencies = [id],
                DependencyInfos = [new DependencyInfo { DependsOnId = id }]
            });
        }

        var scheduler = new ParallelScheduler(DependencyGraph.Build(tests));
        var index = 0;
        await foreach (var batch in scheduler.GetExecutionBatchesAsync(CancellationToken.None))
        {
            var test = Assert.Single(batch.Tests);
            Assert.Equal(tests[index].Id, test.Id);
            Assert.Equal(index > 0, batch.IsSkipBatch);
            if (index++ == 0)
            {
                scheduler.ReportOutcome(test.Id, TestOutcome.Failed);
            }
        }
        Assert.Equal(tests.Count, index);
    }

    [Test]
    public async Task SingleReadyNode_PreservesConstraintsAsync()
    {
        var serial = CreateTest("serial", constraintKeys: ["db", "db"]);
        var keyed = Assert.Single(await CollectBatchesAsync(new ParallelScheduler(DependencyGraph.Build([serial]))));
        Assert.True(keyed.IsSerial);
        Assert.Equal(1, keyed.MaxDegreeOfParallelism);

        var test = CreateTest("limited", parallelLimit: 3);
        var limited = Assert.Single(await CollectBatchesAsync(new ParallelScheduler(DependencyGraph.Build([test]))));
        Assert.False(limited.IsSerial);
        Assert.Equal(3, limited.MaxDegreeOfParallelism);
    }

    [Test]
    public async Task ParallelLimitGroups_PreservePriorityAndStableTieOrderAsync()
    {
        var tests = new[]
        {
            CreateTest("low", priority: -1, parallelLimit: 2),
            CreateTest("first", priority: 1, parallelLimit: 2),
            CreateTest("other", priority: 2, parallelLimit: 3),
            CreateTest("second", priority: 1, parallelLimit: 2)
        };
        var batches = await CollectBatchesAsync(new ParallelScheduler(DependencyGraph.Build(tests)));
        Assert.Equal(2, batches.Count);
        Assert.Equal(3, batches[0].MaxDegreeOfParallelism);
        Assert.Equal(new[] { "first", "second", "low" }, batches[1].Tests.Select(t => t.Id.Value).ToArray());
    }

    private static string[] Sequences(TestBatch batch) =>
        batch.Sequences!.Select(static tests => string.Join(",", tests.Select(static test => test.Id.Value))).ToArray();

    private static List<TestCaseDescriptor> CreateTests(
        int count,
        int? parallelLimit = null,
        bool notInParallel = false)
    {
        var tests = new List<TestCaseDescriptor>(count);
        for (var index = 0; index < count; index++)
        {
            tests.Add(CreateTest(
                $"test.{index}",
                parallelLimit: parallelLimit,
                notInParallel: notInParallel));
        }

        return tests;
    }

    private static TestCaseDescriptor CreateTest(
        string id,
        int priority = 0,
        int? parallelLimit = null,
        bool notInParallel = false,
        IReadOnlyList<string>? constraintKeys = null) =>
        TestCaseDescriptorBuilder
            .ForReflectionActivation(id, typeof(ParallelSchedulerTests))
            .WithMethodName(nameof(CreateTest))
            .WithPriority(priority)
            .WithParallel(new ParallelInfo
            {
                ParallelLimit = parallelLimit,
                NotInParallel = notInParallel || constraintKeys is { Count: > 0 },
                ConstraintKeys = constraintKeys ?? Array.Empty<string>()
            })
            .Build();

    private static Task<List<TestBatch>> CollectBatchesAsync(ParallelScheduler scheduler) =>
        CollectBatchesAsync(scheduler.GetExecutionBatchesAsync(CancellationToken.None));

    private static async Task<List<TestBatch>> CollectBatchesAsync(IAsyncEnumerable<TestBatch> source)
    {
        var batches = new List<TestBatch>();
        await foreach (var batch in source)
        {
            batches.Add(batch);
        }

        return batches;
    }
}
