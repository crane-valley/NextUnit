namespace NextUnit.SampleTests;

public class TimeoutTests
{
    [Test]
    [Timeout(5000)]
    public void TestWithTimeout_Passes()
    {
        Assert.True(true);
    }

    [Test]
    [Explicit("Demonstrates a failing timeout. Run with --explicit --test-name TestWithTimeout_TimesOutAsync.")]
    [Timeout(100)]
    public async Task TestWithTimeout_TimesOutAsync()
    {
        await Task.Delay(500);
        Assert.True(true);
    }

    [Test]
    [Timeout(2000)]
    public async Task TestWithTimeout_AsyncPassesAsync()
    {
        await Task.Delay(100);
        Assert.True(true);
    }

    [Test]
    [Timeout(1000)]
    public void TestWithTimeout_QuickExecution()
    {
        Assert.True(true);
    }
}

[Timeout(3000)]
public class ClassLevelTimeoutTests
{
    [Test]
    public void TestInheritsClassTimeout()
    {
        Assert.True(true);
    }

    [Test]
    [Timeout(1000)]
    public void TestOverridesClassTimeout()
    {
        Assert.True(true);
    }

    [Test]
    public async Task AsyncTestInheritsClassTimeoutAsync()
    {
        await Task.Delay(100);
        Assert.True(true);
    }
}
