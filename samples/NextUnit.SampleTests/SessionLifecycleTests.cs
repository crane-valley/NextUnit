namespace NextUnit.SampleTests;

[NotInParallel]
public class SessionLifecycleTests
{
    private static int _sessionSetupCount;

    [Before(LifecycleScope.Session)]
    public static void SessionSetup()
    {
        _sessionSetupCount++;
    }

    [After(LifecycleScope.Session)]
    public static void SessionTeardown()
    {
        _sessionSetupCount = 0;
    }

    [Test]
    public static void SessionTest1()
    {
        Assert.Equal(1, _sessionSetupCount);
    }

    [Test]
    public static void SessionTest2()
    {
        Assert.Equal(1, _sessionSetupCount);
    }

    [Test]
    public static void SessionTest3()
    {
        Assert.Equal(1, _sessionSetupCount);
    }
}
