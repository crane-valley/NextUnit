namespace NextUnit.SampleTests;

/// <summary>
/// Tests demonstrating class-scoped lifecycle functionality.
/// </summary>
[NotInParallel]
public class ClassLifecycleTests
{
    private static int _classSetupCount;
    private int _testSetupCount;

    [Before(LifecycleScope.Class)]
    public static void ClassSetup()
    {
        _classSetupCount++;
    }

    [After(LifecycleScope.Class)]
    public static void ClassTeardown()
    {
        _classSetupCount = 0;
    }

    [Before(LifecycleScope.Test)]
    public void TestSetup()
    {
        _testSetupCount++;
    }

    [Test]
    public void FirstTest()
    {
        Assert.Equal(1, _classSetupCount);
        Assert.Equal(1, _testSetupCount);
    }

    [Test]
    public void SecondTest()
    {
        Assert.Equal(1, _classSetupCount);
        Assert.Equal(1, _testSetupCount);
    }

    [Test]
    public void ThirdTest()
    {
        Assert.Equal(1, _classSetupCount);
        Assert.Equal(1, _testSetupCount);
    }
}

/// <summary>
/// Second test class to verify class-scoped lifecycle isolation.
/// </summary>
public class SecondClassLifecycleTests
{
    private static int _setupCount;

    [Before(LifecycleScope.Class)]
    public void Setup()
    {
        _setupCount++;
    }

    [After(LifecycleScope.Class)]
    public static void Teardown()
    {
        _setupCount = 0;
    }

    [Test]
    public void Test1()
    {
        // Each class gets its own setup
        Assert.Equal(1, _setupCount);
    }

    [Test]
    public void Test2()
    {
        // Setup should still be 1 for this class
        Assert.Equal(1, _setupCount);
    }
}
