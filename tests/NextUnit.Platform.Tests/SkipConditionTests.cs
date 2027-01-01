using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

public sealed class SkipConditionTests
{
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
    public async Task Condition_KeepsADeferredSourceUnreadAsync()
    {
        var sink = new RecordingSink();

        await new TestExecutionEngine().RunAsync([Deferred(static () => "offline")], sink, CancellationToken.None);

        Assert.Equal("offline", Assert.Single(sink.Skipped).SkipReason);
        Assert.Empty(sink.Errors);
    }

    [Test]
    public async Task ThrowingCondition_IsAnErrorThatBlocksDependentsAsync()
    {
        var failure = new InvalidOperationException("no permission");
        var broken = Case("broken", () => throw failure);
        var dependent = new TestCaseDescriptor
        {
            Id = new TestCaseId("dependent"),
            TestClass = typeof(Target),
            TestClassFactory = static (_, _) => new Target(),
            TestMethod = static (_, _) => Task.CompletedTask,
            Dependencies = [broken.Id],
            DependencyInfos = [new DependencyInfo { DependsOnId = broken.Id }]
        };
        var sink = new RecordingSink();

        await new TestExecutionEngine().RunAsync([broken, dependent, Case("other", null)], sink, CancellationToken.None);

        var (test, exception) = Assert.Single(sink.Errors);
        Assert.Equal("broken", test.Id.Value);
        Assert.Same(failure, exception);
        Assert.Equal("dependent", Assert.Single(sink.Skipped).Id.Value);
        Assert.Equal("other", Assert.Single(sink.Passed).Id.Value);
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

    private static TestCaseDescriptor Case(string id, Func<string?>? condition) => new()
    {
        Id = new TestCaseId(id),
        TestClass = typeof(Target),
        TestClassFactory = static (_, _) => new Target(),
        TestMethod = static (_, _) => Task.CompletedTask,
        SkipCondition = condition
    };

    private static TestCaseDescriptor Deferred(Func<string?> condition) =>
        TestDataExpander.ExpandSingle(new TestDataDescriptor
        {
            BaseId = "Tests.Deferred",
            TestClass = typeof(Target),
            DeferredEnumeration = true,
            SkipCondition = condition,
            DataSourceProvider = static () => throw new InvalidOperationException("the source was read")
        }, CancellationToken.None).Single();

    private sealed class Target;
}
