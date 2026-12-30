namespace NextUnit.SampleTests;

public class SkipTests
{
    [Test]
    public void ThisTestRuns()
    {
        Assert.True(true);
    }

    [Test]
    [Skip("This feature is not yet implemented")]
    public void SkippedWithReason()
    {
        Assert.True(false, "This should not be executed");
    }

    [Test]
    [Skip("Waiting for bug fix #123")]
    public void SkippedWaitingForFix()
    {
        throw new InvalidOperationException("This should not be executed");
    }

    [Test]
    public void AnotherTestThatRuns()
    {
        Assert.Equal(2 + 2, 4);
    }

    [Test]
    public void RuntimeSkipWithReason()
    {
        var requiredService = Environment.GetEnvironmentVariable("REQUIRED_SERVICE_FOR_TEST");
        if (string.IsNullOrEmpty(requiredService))
        {
            Assert.Skip("Required service environment variable not set");
        }

        Assert.True(true);
    }

    [Test]
    public void ConditionalSkipWhen()
    {
        Assert.SkipWhen(!Environment.Is64BitProcess, "Test requires 64-bit process");
        Assert.True(Environment.Is64BitProcess);
    }

    [Test]
    public void ConditionalSkipUnless()
    {
        Assert.SkipUnless(Environment.Is64BitProcess, "Test requires 64-bit process");
        Assert.True(Environment.Is64BitProcess);
    }

    [Test]
    public void PlatformSpecificSkipOnLinux()
    {
        Assert.SkipOnLinux("This test does not run on Linux");
        Assert.True(true, "Test ran successfully on non-Linux platform");
    }

    [Test]
    public void PlatformSpecificSkipOnMacOS()
    {
        Assert.SkipOnMacOS("This test does not run on macOS");
        Assert.True(true, "Test ran successfully on non-macOS platform");
    }

    [Test]
    public void RuntimeSkipBasedOnCondition()
    {
        var debugMode = false;
#if DEBUG
        debugMode = true;
#endif
        Assert.SkipWhen(!debugMode, "This test only runs in DEBUG mode");
        Assert.True(debugMode);
    }
}
