using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

public sealed class SkipConditionTests
{
    private const string MethodId = "Tests.Method";

    [Test]
    public async Task Condition_SkipsBeforeAnySetupAndIsReadOncePerMethodAsync()
    {
        var reads = 0;
        var calls = new List<string>();
        Func<string?> skip = () => { reads++; return "needs a database"; };
        Func<string?> run = () => { reads++; return null; };
        var engine = new TestExecutionEngine();
        engine.SetGlobalAssemblyLifecycle(
            [(_, _) => { calls.Add($"assembly after {reads}"); return Task.CompletedTask; }], afterMethods: null);
        var sink = new RecordingSink();

        await engine.RunAsync(
            [Case("skipped[0]", skip), Case("skipped[1]", skip), Case("run[0]", run), Case("run[1]", run)],
            sink, CancellationToken.None);

        Assert.Equal(2, reads);
        Assert.Equal(["assembly after 2"], calls);
        Assert.Equal(["skipped[0]", "skipped[1]"], sink.Skipped.Select(static test => test.Id.Value).Order().ToArray());
        Assert.All(sink.Skipped, static test => Assert.Equal("needs a database", test.SkipReason));
        Assert.Equal(["run[0]", "run[1]"], sink.Passed.Select(static test => test.Id.Value).Order().ToArray());
    }

    [Test]
    public async Task Condition_IsReadOnceForRowsInSeveralGeneratedClassesAsync()
    {
        var reads = 0;
        var metadata = new TestMethodMetadata();
        var sink = new RecordingSink();

        await new TestExecutionEngine().RunAsync(
            [Case("row[0]", () => $"read {++reads}", metadata), Case("row[1]", () => $"read {++reads}", metadata)],
            sink, CancellationToken.None);

        Assert.Equal(["read 1", "read 1"], sink.Skipped.Select(static test => test.SkipReason).ToArray());
    }

    [Test]
    public async Task AssemblyHooks_StayOutOnlyWhenAConditionLeavesNoTestAsync()
    {
        var calls = 0;
        LifecycleMethodDelegate count = (_, _) => { calls++; return Task.CompletedTask; };
        var engine = new TestExecutionEngine();
        engine.SetGlobalAssemblyLifecycle([count], [count]);
        var sink = new RecordingSink();

        await engine.RunAsync(
            [
                Case("static", null).WithSkipReason("disabled"),
                Case("conditional", static () => "offline"),
                Case("broken", static () => throw new InvalidOperationException())
            ],
            sink, CancellationToken.None);
        await engine.RunAsync(
            [Case("static", null).WithSkipReason("disabled"), Deferred(static () => throw new InvalidOperationException())],
            sink, CancellationToken.None);

        Assert.Equal(0, calls);
        Assert.Equal(3, sink.Skipped.Count);
        Assert.Equal(2, sink.Errors.Count);

        await engine.RunAsync([Case("static", static () => "offline").WithSkipReason("disabled")], sink, CancellationToken.None);
        Assert.Equal(2, calls);
    }

    [Test]
    public async Task Condition_KeepsADeferredSourceUnreadAsync()
    {
        var sink = new RecordingSink();

        await new TestExecutionEngine().RunAsync([Deferred(static () => "offline")], sink, CancellationToken.None);

        Assert.Equal("offline", Assert.Single(sink.Skipped).SkipReason);
        Assert.Empty(sink.Errors);
    }

    [Test]
    [Arguments("plain")]
    [Arguments("row")]
    [Arguments("deferred")]
    public async Task ThrowingCondition_IsAnErrorThatBlocksDependentsAsync(string kind)
    {
        var failure = new InvalidOperationException("no permission");
        var broken = kind == "deferred"
            ? Deferred(() => throw failure)
            : Case(kind == "row" ? MethodId + "[0]" : MethodId, () => throw failure);
        var dependent = Case("dependent", null, dependsOn: MethodId);
        var sink = new RecordingSink();

        await new TestExecutionEngine().RunAsync([broken, dependent, Case("other", null)], sink, CancellationToken.None);

        var (test, exception) = Assert.Single(sink.Errors);
        Assert.Equal(broken.Id, test.Id);
        Assert.Same(failure, exception);
        Assert.Equal("dependent", Assert.Single(sink.Skipped).Id.Value);
        Assert.Equal("other", Assert.Single(sink.Passed).Id.Value);
    }

    [Test]
    [Arguments("dependency")]
    [Arguments("data")]
    [Arguments("setup")]
    public async Task ThrowingCondition_KeepsItsErrorWhenTheTestCouldNotRunAnywayAsync(string obstacle)
    {
        var failure = new InvalidOperationException("no permission");
        var engine = new TestExecutionEngine();
        List<TestCaseDescriptor> tests =
        [
            Case("broken", () => throw failure, dependsOn: "other"),
            obstacle == "dependency" ? Case("other", null).WithSkipReason("disabled") : Case("other", null)
        ];
        if (obstacle == "data")
        {
            tests.AddRange(TestDataExpander.ExpandSingle(new TestDataDescriptor
            {
                BaseId = MethodId,
                DataSourceProvider = static () => new[]
                {
                    new TestDataReference<object?[]>("row", "v1", static (_, _, _) => new((TestDataValue<object?[]>?)null))
                },
                ParameterTypes = [typeof(int)],
                TestClassFactory = static (_, _) => new Target(),
                TestMethodWithArguments = static (_, _, _) => Task.CompletedTask
            }));
        }
        else if (obstacle == "setup")
        {
            engine.SetGlobalAssemblyLifecycle([static (_, _) => throw new InvalidOperationException("setup")], afterMethods: null);
        }

        var sink = new RecordingSink();
        await engine.RunAsync(tests, sink, CancellationToken.None);

        Assert.Same(failure, Assert.Single(sink.Errors.Where(static error => error.Test.Id.Value == "broken").ToList()).Exception);
        Assert.DoesNotContain("broken", sink.Skipped.Select(static test => test.Id.Value).ToArray());
    }

    [Test]
    public async Task ReusedEngine_ReadsConditionsAgainAsync()
    {
        string? reason = "first run";
        var test = Case("test", () => reason);
        var engine = new TestExecutionEngine();
        var first = new RecordingSink();
        var second = new RecordingSink();

        await engine.RunAsync([test], first, CancellationToken.None);
        reason = null;
        await engine.RunAsync([test], second, CancellationToken.None);

        Assert.Single(first.Skipped);
        Assert.Single(second.Passed);
    }

    private static TestCaseDescriptor Case(
        string id, Func<string?>? condition, TestMethodMetadata? metadata = null, string? dependsOn = null) => new()
        {
            Id = new TestCaseId(id),
            TestClass = typeof(Target),
            TestClassFactory = static (_, _) => new Target(),
            TestMethod = static (_, _) => Task.CompletedTask,
            SkipCondition = condition,
            MethodMetadata = metadata,
            Dependencies = dependsOn is null ? [] : [new TestCaseId(dependsOn)],
            DependencyInfos = dependsOn is null ? [] : [new DependencyInfo { DependsOnId = new TestCaseId(dependsOn) }]
        };

    private static TestCaseDescriptor Deferred(Func<string?> condition) =>
        TestDataExpander.ExpandSingle(new TestDataDescriptor
        {
            BaseId = MethodId,
            TestClass = typeof(Target),
            DeferredEnumeration = true,
            SkipCondition = condition,
            DataSourceProvider = static () => throw new InvalidOperationException("the source was read")
        }, CancellationToken.None).Single();

    private sealed class Target;
}
