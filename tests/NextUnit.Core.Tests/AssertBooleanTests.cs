namespace NextUnit.Core.Tests;

public class AssertBooleanTests
{
    [Test]
    public void True_ConditionTrue_DoesNotThrow()
    {
        Assert.True(true);
    }

    [Test]
    public void True_ConditionFalse_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.True(false));
        Assert.Contains("Expected true but was false", ex.Message);
    }

    [Test]
    public void True_ConditionFalse_UsesCustomMessage()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.True(false, "custom boolean message"));
        Assert.Equal("custom boolean message", ex.Message);
    }

    [Test]
    public void False_ConditionFalse_DoesNotThrow()
    {
        Assert.False(false);
    }

    [Test]
    public void False_ConditionTrue_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.False(true));
        Assert.Contains("Expected false but was true", ex.Message);
    }

    [Test]
    public void False_ConditionTrue_UsesCustomMessage()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.False(true, "custom false message"));
        Assert.Equal("custom false message", ex.Message);
    }

    [Test]
    public void NullableConditions_FailOnNullAndTheOtherValue()
    {
        bool? yes = true, no = false, none = null;
        Assert.True(yes);
        Assert.False(no);

        Assert.Equal("Expected true but was null.", Assert.Throws<AssertionFailedException>(() => Assert.True(none)).Message);
        Assert.Equal("Expected true but was false.", Assert.Throws<AssertionFailedException>(() => Assert.True(no)).Message);
        Assert.Equal("Expected false but was null.", Assert.Throws<AssertionFailedException>(() => Assert.False(none)).Message);
        Assert.Equal("Expected false but was true.", Assert.Throws<AssertionFailedException>(() => Assert.False(yes)).Message);
        Assert.Equal("custom", Assert.Throws<AssertionFailedException>(() => Assert.True(none, "custom")).Message);
    }
}
