using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

public sealed class ParallelSchedulerTests
{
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
        var parallel = Assert.Single(batches.Where(batch => !batch.IsSerial));
        Assert.Equal(new[] { "four", "five" }, parallel.Tests.Select(test => test.Id.Value).ToArray());
        var keyed = Assert.Single(batches.Where(batch => batch.ConstraintKeys.Contains("db")));
        Assert.Equal(2, keyed.Tests.Count);
        Assert.Equal(2, parallel.MaxDegreeOfParallelism);
        Assert.True(batches.Where(batch => batch.IsSerial).All(batch => batch.MaxDegreeOfParallelism == 1));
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

        var batch = Assert.Single(batches);
        Assert.True(batch.IsSerial);
        Assert.Equal(
            new[] { "high", "normal", "low" },
            batch.Tests.Select(static test => test.Id.Value).ToArray());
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
        Assert.Equal("db", Assert.Single(keyed.ConstraintKeys));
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

    private static async Task<List<TestBatch>> CollectBatchesAsync(ParallelScheduler scheduler)
    {
        var batches = new List<TestBatch>();
        await foreach (var batch in scheduler.GetExecutionBatchesAsync(CancellationToken.None))
        {
            batches.Add(batch);
        }

        return batches;
    }
}
