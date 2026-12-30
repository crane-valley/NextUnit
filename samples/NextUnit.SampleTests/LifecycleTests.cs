namespace NextUnit.SampleTests;

public class LifecycleTests
{
    private int _instanceSetupCount;

    [Before(LifecycleScope.Test)]
    public void Setup()
    {
        _instanceSetupCount++;
    }

    [After(LifecycleScope.Test)]
    public void Teardown()
    {
    }

    [Test]
    public void FirstTest()
    {
        Assert.Equal(1, _instanceSetupCount);
    }

    [Test]
    public void SecondTest()
    {
        Assert.Equal(1, _instanceSetupCount);
    }
}
