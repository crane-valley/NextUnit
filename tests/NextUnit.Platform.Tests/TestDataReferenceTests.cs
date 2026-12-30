using NextUnit.Core;
using NextUnit.Internal;

namespace NextUnit.Platform.Tests;

public sealed class TestDataReferenceTests
{
    [Test]
    public void IdentityAndLabels_UseThePublicRowRules()
    {
        foreach (var invalid in new[] { "", "a.b", "x]#1", "a\nb", "é", new string('a', 65) })
        {
            Assert.Throws<ArgumentException>(() => new TestDataReference<int>(invalid, "v", Load));
            Assert.Throws<ArgumentException>(() => new TestDataReference<int>("k", invalid, Load));
            Assert.Throws<ArgumentException>(() => new TestDataValue<int>("k", invalid, 1));
        }

        Assert.Throws<ArgumentNullException>(() => new TestDataReference<int>("k", "v", null!));
        Assert.Throws<ArgumentException>(() => new TestDataReference<int>("k", "v", Load, tags: [" "]));
        var labels = new[] { "public" };
        var entry = new TestDataReference<int>("k", "v", Load, categories: labels);
        labels[0] = "changed";
        Assert.Equal("public", Assert.Single(entry.Categories));
        Assert.Equal("k", entry.DisplayName);

        static ValueTask<TestDataValue<int>?> Load(string key, string version, CancellationToken token) =>
            throw new InvalidOperationException("Discovery cannot read values.");
    }

    [Test]
    public async Task RepeatsAndRetries_ShareOneReadPerRunAndIsolateArgumentsAsync()
    {
        var reads = 0;
        var attempts = 0;
        var row = new TestDataReference<(int, string?)>("A", "v1", async (key, version, token) =>
        {
            await Task.Yield();
            return new(key, version, (++reads, null));
        });
        var source = new TestDataDescriptor
        {
            BaseId = "Suite.Run",
            MethodName = "Run",
            DataSourceProvider = () => new[] { row },
            RepeatCount = 2,
            Retry = new RetryInfo { Count = 2 },
            ParameterTypes = [typeof(int), typeof(string), typeof(CancellationToken)],
            TestClassFactory = static (_, _) => new object(),
            TestMethodWithArguments = (_, args, _) =>
            {
                Interlocked.Increment(ref attempts);
                var context = TestContext.Current!;
                Assert.Equal(reads, (int)args[0]!);
                Assert.Null(args[1]);
                if (context.RetryAttempt == 1)
                {
                    context.Arguments![0] = -1;
                    throw new InvalidOperationException("Retry");
                }
                return Task.CompletedTask;
            }
        };
        var cases = TestDataExpander.ExpandSingle(source).ToArray();
        Assert.Equal(0, reads);
        Assert.Equal(2, cases.Length);
        Assert.EndsWith("[ref-A.v1]#1", cases[1].Id.Value);
        var engine = new TestExecutionEngine();
        for (var run = 1; run <= 2; run++)
        {
            var sink = new RecordingSink();
            await engine.RunAsync(cases, sink, default);
            Assert.Equal(2, sink.Passed.Count);
            Assert.Equal(run, reads);
            Assert.Equal(run * 4, attempts);
            Assert.All(cases, test => Assert.Null(test.Arguments));
        }
    }

    [Test]
    [Arguments("missing")]
    [Arguments("key")]
    [Arguments("version")]
    [Arguments("arity")]
    [Arguments("cancelled")]
    public async Task InvalidRead_RejectsTheWholeSelectionBeforeAssemblySetupAsync(string failure)
    {
        var reads = new List<string>();
        var ran = false;
        var engine = new TestExecutionEngine();
        Task OnRun(object instance, CancellationToken token)
        {
            ran = true;
            return Task.CompletedTask;
        }
        engine.SetGlobalAssemblyLifecycle([OnRun], [OnRun]);
        TestDataReference<object?[]> Row(string id, string? skip = null) => new(id, "v1", (key, version, _) =>
        {
            reads.Add(key);
            TestDataValue<object?[]>? value = (key, failure) switch
            {
                ("B", "missing") => null,
                ("B", "key") => new("b", version, ["secret"]),
                ("B", "version") => new(key, "V1", ["secret"]),
                ("B", "arity") => new(key, version, ["secret", 42]),
                ("B", "cancelled") => throw new OperationCanceledException(),
                _ => new(key, version, [1])
            };
            return new(value);
        }, skipReason: skip);

        var descriptor = new TestDataDescriptor
        {
            BaseId = "Suite.Run",
            DataSourceProvider = () => new[] { Row("skip", "disabled"), Row("A"), Row("B"), Row("C") },
            ParameterTypes = [typeof(int)],
            TestClassFactory = static (_, _) => new object(),
            TestMethodWithArguments = (instance, _, token) => OnRun(instance, token)
        };
        var sink = new RecordingSink();
        await engine.RunAsync(TestDataExpander.ExpandSingle(descriptor), sink, default);
        Assert.False(ran);
        Assert.Equal(new[] { "A", "B" }, reads.ToArray());
        var error = Assert.Single(sink.Errors);
        Assert.EndsWith("[ref-B.v1]", error.Test.Id.Value);
        Assert.False(error.Exception.Message.Contains("secret", StringComparison.Ordinal));
        Assert.Empty(sink.Passed);
        Assert.Equal(3, sink.Skipped.Count);
        Assert.Contains(sink.Skipped, test => test.SkipReason == "disabled");
    }

    [Test]
    public async Task MissingPrerequisite_StopsBeforeAnyReadAsync()
    {
        var reads = 0;
        var source = new TestDataDescriptor
        {
            BaseId = "Suite.Run",
            Dependencies = [new("Suite.Missing")],
            DataSourceProvider = () => new[]
            {
                new TestDataReference<int>("A", "v1", (key, version, _) =>
                    new(new TestDataValue<int>(key, version, ++reads)))
            },
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask
        };
        var engine = new TestExecutionEngine();
        await Assert.ThrowsAsync<MissingDependencyException>(() =>
            engine.RunAsync(TestDataExpander.ExpandSingle(source), new RecordingSink(), default));
        Assert.Equal(0, reads);
    }

    [Test]
    public async Task CancellationBeforeLoadFailure_DoesNotPublishAPartialResultAsync()
    {
        using var cancellation = new CancellationTokenSource();
        var row = new TestDataReference<int>("A", "v1", (_, _, _) =>
        {
            cancellation.Cancel();
            throw new IOException("Store closed during cancellation");
        });
        var source = new TestDataDescriptor
        {
            BaseId = "Suite.Run",
            DataSourceProvider = () => new[] { row },
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask
        };
        var sink = new RecordingSink();
        var engine = new TestExecutionEngine();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            engine.RunAsync(TestDataExpander.ExpandSingle(source), sink, cancellation.Token));
        Assert.Empty(sink.Reports);
    }

    [Test]
    public async Task CancelledRun_StopsWaitingForAnUncooperativeLoaderAsync()
    {
        var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new TaskCompletionSource<TestDataValue<int>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var row = new TestDataReference<int>("A", "v1", (_, _, token) =>
        {
            entered.SetResult(token);
            return new(pending.Task);
        });
        var sink = new RecordingSink();
        var source = new TestDataDescriptor
        {
            BaseId = "Suite.Run",
            DataSourceProvider = () => new[] { row },
            TestMethodWithArguments = static (_, _, _) => throw new InvalidOperationException("Unexpected body")
        };

        using var cancellation = new CancellationTokenSource();
        var timeout = TimeSpan.FromSeconds(10);
        var run = new TestExecutionEngine().RunAsync(TestDataExpander.ExpandSingle(source), sink, cancellation.Token);
        try
        {
            Assert.Equal(cancellation.Token, await entered.Task.WaitAsync(timeout));
            cancellation.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() => run.WaitAsync(timeout));
            Assert.Empty(sink.Reports);
        }
        finally
        {
            pending.TrySetException(new InvalidOperationException("Late failure"));
        }
    }
}
