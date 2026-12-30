using NextUnit.Core;

namespace NextUnit.SampleTests;

public class RetryTests
{
    private static int _retryCounter;
    private static int _flakyCounter;

    [Test]
    public void RegularTestWithoutRetry()
    {
        Assert.True(true);
    }

    [Test]
    [Retry(3)]
    public void RetryEventuallyPasses()
    {
        var attempt = Interlocked.Increment(ref _retryCounter);
        if (attempt < 3)
        {
            Assert.True(false, $"Intentional failure on attempt {attempt}");
        }
        Assert.True(true, "Passed on third attempt");
    }

    [Test]
    [Retry(2, 100)]
    public void RetryWithDelay()
    {
        Assert.True(true, "This test passes immediately");
    }

    [Test]
    [Flaky("Known intermittent issue due to timing")]
    public void FlakyTestMarkedAsFlaky()
    {
        Assert.True(true);
    }

    [Test]
    [Flaky]
    [Retry(3)]
    public void FlakyTestWithRetry()
    {
        var attempt = Interlocked.Increment(ref _flakyCounter);
        if (attempt < 2)
        {
            Assert.True(false, $"Intentional failure on attempt {attempt}");
        }
        Assert.True(true, "Passed on second attempt");
    }

    [Test]
    [Retry(2)]
    public void RetryAttemptIsVisibleInTheContext()
    {
        Assert.True(TestContext.Current!.RetryAttempt >= 1);
    }

    [Before(LifecycleScope.Class)]
    public void ResetCounters()
    {
        Interlocked.Exchange(ref _retryCounter, 0);
        Interlocked.Exchange(ref _flakyCounter, 0);
    }
}

public sealed class RetryOnTransientFailure : IRetryPolicy
{
    public ValueTask<bool> ShouldRetryAsync(RetryContext context) =>
        ValueTask.FromResult(context.Exception is TimeoutException);
}

public class SelectiveRetryTests
{
    private static int _transientCounter;

    [Test]
    [Retry<RetryOnTransientFailure>(3)]
    public void RetriesOnlyTheFailuresThePolicyAccepts()
    {
        var attempt = Interlocked.Increment(ref _transientCounter);
        if (attempt < 3)
        {
            throw new TimeoutException($"Intentional transient failure on attempt {attempt}");
        }

        Assert.Equal(3, TestContext.Current!.RetryAttempt);
    }

    [Before(LifecycleScope.Class)]
    public void ResetCounters()
    {
        Interlocked.Exchange(ref _transientCounter, 0);
    }
}

[Retry(2)]
public class ClassLevelRetryTests
{
    private static int _classRetryCounter;

    [Test]
    public void InheritedRetryFromClass()
    {
        var attempt = Interlocked.Increment(ref _classRetryCounter);
        if (attempt < 2)
        {
            Assert.True(false, $"Intentional failure on attempt {attempt}");
        }
        Assert.True(true, "Passed on second attempt");
    }

    [Test]
    [Retry(3)]
    public void MethodOverridesClassRetry()
    {
        Assert.True(true, "This test has 3 retries");
    }

    [Before(LifecycleScope.Class)]
    public void ResetCounters()
    {
        Interlocked.Exchange(ref _classRetryCounter, 0);
    }
}

[Flaky("All tests in this class are known to be flaky")]
public class FlakyTestClass
{
    [Test]
    public void AllTestsInClassAreFlaky()
    {
        Assert.True(true);
    }

    [Test]
    [Flaky("This specific test has its own flaky reason")]
    public void IndividualFlakyReason()
    {
        Assert.True(true);
    }
}
