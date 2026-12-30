namespace NextUnit.SampleTests;

public class ExplicitTests
{
    [Test]
    [Explicit]
    public void ExplicitTest_NoReason()
    {
        Assert.Equal(2, 1 + 1);
    }

    [Test]
    [Explicit("Requires manual database setup")]
    public void ExplicitTest_WithReason()
    {
        Assert.Contains("ell", "Hello");
    }

    [Test]
    public void NormalTest_ShouldAlwaysRun()
    {
        Assert.True(true);
    }
}

[Explicit("Long-running performance tests")]
public class ExplicitClassTests
{
    [Test]
    public void TestInExplicitClass()
    {
        Assert.Equal(42, 42);
    }

    [Test]
    public void AnotherTestInExplicitClass()
    {
        Assert.Contains("plic", "explicit");
    }
}
