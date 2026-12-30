namespace NextUnit.SampleTests;

public class AssemblyLifecycleTests
{
    private static int _assemblySetupCount;

    [Before(LifecycleScope.Assembly)]
    public static void AssemblySetup()
    {
        _assemblySetupCount++;
    }

    [After(LifecycleScope.Assembly)]
    public static void AssemblyTeardown()
    {
        _assemblySetupCount = 0;
    }

    [Test]
    public void FirstAssemblyTest()
    {
        Assert.Equal(1, _assemblySetupCount);
    }

    [Test]
    public void SecondAssemblyTest()
    {
        Assert.Equal(1, _assemblySetupCount);
    }
}
