namespace NextUnit.Core.Tests;

public class AssertTypeTests
{
    [Test]
    public void IsType_RequiresTheExactType()
    {
        object error = new ArgumentNullException("name");
        Assert.Equal("name", Assert.IsType<ArgumentNullException>(error).ParamName);

        var mismatch = Assert.Throws<AssertionFailedException>(() => Assert.IsType<ArgumentException>(error));
        Assert.Equal("Expected type: System.ArgumentException\nActual type: System.ArgumentNullException", mismatch.Message);
        Assert.Contains("Actual type: <null>", Assert.Throws<AssertionFailedException>(() => Assert.IsType<string>(null)).Message);
        Assert.Equal("custom", Assert.Throws<AssertionFailedException>(() => Assert.IsType<string>(1, "custom")).Message);
    }

    [Test]
    public void IsAssignableFrom_AcceptsDerivedTypesAndInterfaces()
    {
        object error = new ArgumentNullException("name");
        Assert.Equal("name", Assert.IsAssignableFrom<ArgumentException>(error).ParamName);
        Assert.Equal(2, Assert.IsAssignableFrom<IReadOnlyCollection<int>>(new List<int> { 1, 2 }).Count);

        var mismatch = Assert.Throws<AssertionFailedException>(() => Assert.IsAssignableFrom<IDisposable>(error));
        Assert.Equal("Expected a value assignable to: System.IDisposable\nActual type: System.ArgumentNullException", mismatch.Message);
        Assert.Throws<AssertionFailedException>(() => Assert.IsAssignableFrom<string>(null));
    }

    [Test]
    public void NegativeTypeChecks_AcceptNullAndOtherTypes()
    {
        object error = new ArgumentNullException("name");
        Assert.IsNotType<ArgumentException>(error);
        Assert.IsNotType<string>(null);
        Assert.IsNotAssignableFrom<IDisposable>(error);
        Assert.IsNotAssignableFrom<string>(null);

        Assert.Equal("Did not expect type: System.ArgumentNullException",
            Assert.Throws<AssertionFailedException>(() => Assert.IsNotType<ArgumentNullException>(error)).Message);
        Assert.Equal("Did not expect a value assignable to: System.ArgumentException\nActual type: System.ArgumentNullException",
            Assert.Throws<AssertionFailedException>(() => Assert.IsNotAssignableFrom<ArgumentException>(error)).Message);
    }
}
