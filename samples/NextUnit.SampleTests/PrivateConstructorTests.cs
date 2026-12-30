using NextUnit.Core;

namespace NextUnit.SampleTests;

public class PrivateConstructorTests
{
    public PrivateConstructorTests()
    {
    }

#pragma warning disable IDE0051 // Remove unused private members - intentionally unused for testing
    private PrivateConstructorTests(ITestOutput output)
    {
    }
#pragma warning restore IDE0051

    [Test]
    public void TestWithPublicParameterlessConstructor()
    {
        Assert.True(true);
    }

    [Test]
    public void AnotherTestVerifyingNoIssue()
    {
        var result = 1 + 1;
        Assert.Equal(2, result);
    }
}
