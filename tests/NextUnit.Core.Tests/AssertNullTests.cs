namespace NextUnit.Core.Tests;

public class AssertNullTests
{
    [Test]
    public void Null_ValueIsNull_DoesNotThrow()
    {
        Assert.Null(null);
    }

    [Test]
    public void Null_ValueIsNotNull_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.Null("value"));
        Assert.Contains("Expected null", ex.Message);
    }

    [Test]
    public void Null_ValueIsNotNull_UsesCustomMessage()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.Null("value", "should be null"));
        Assert.Equal("should be null", ex.Message);
    }

    [Test]
    public void NotNull_ValueIsNotNull_DoesNotThrow()
    {
        Assert.NotNull("value");
    }

    [Test]
    public void NotNull_ValueIsNull_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.NotNull(null));
        Assert.Contains("Expected non-null", ex.Message);
    }

    [Test]
    public void NotNull_ValueIsNull_UsesCustomMessage()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.NotNull(null, "must not be null"));
        Assert.Equal("must not be null", ex.Message);
    }

    [Test]
    public void PassedChecks_RemoveTheNullWarning()
    {
        string? text = Environment.NewLine.Length > 0 ? "text" : null;
        Assert.NotNull(text);
        Assert.Equal(4, text.Length);

        string? other = Environment.NewLine.Length > 0 ? "other" : null;
        Assert.True(other is not null);
        Assert.Equal(5, other.Length);

        string? third = Environment.NewLine.Length > 0 ? "third" : null;
        Assert.False(third is null);
        Assert.Equal(5, third.Length);
    }

    [Test]
    public void NotNull_ReturnsTheValueOfANullable()
    {
        int? value = 5;
        int? none = null;
        Assert.Equal(5, Assert.NotNull(value));
        Assert.Equal("Expected non-null.", Assert.Throws<AssertionFailedException>(() => Assert.NotNull(none)).Message);
    }
}
