namespace NextUnit.SampleTests;

[Category("Integration")]
public class CategoryAndTagTests
{
    [Test]
    [Category("Database")]
    [Tag("Slow")]
    public void DatabaseQuery_ReturnsResults()
    {
        Assert.True(true);
    }

    [Test]
    [Category("API")]
    [Tag("Fast")]
    public void ApiCall_ReturnsSuccess()
    {
        Assert.True(true);
    }

    [Test]
    [Category("Database")]
    [Category("API")]
    [Tag("Slow")]
    [Tag("RequiresNetwork")]
    public void IntegrationTest_DatabaseAndApi()
    {
        Assert.True(true);
    }

    [Test]
    [Tag("Fast")]
    public void UnitTest_SimpleLogic()
    {
        var result = 2 + 2;
        Assert.Equal(4, result);
    }
}

public class UncategorizedTests
{
    [Test]
    [Tag("Smoke")]
    public void SmokeTest_BasicFunctionality()
    {
        Assert.NotNull(this);
    }

    [Test]
    public void PlainTest_NoMetadata()
    {
        Assert.True(true);
    }
}
