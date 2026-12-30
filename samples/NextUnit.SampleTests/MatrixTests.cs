namespace NextUnit.SampleTests;

public class MatrixTests
{
    [Test]
    public void TestAddition(
        [Matrix(1, 2, 3)] int a,
        [Matrix(10, 20)] int b)
    {
        var result = a + b;
        Assert.True(result > 0);
        Assert.True(result <= 23);
    }

    [Test]
    public void TestStringConcatenation(
        [Matrix("Hello", "Hi")] string greeting,
        [Matrix("World", "There")] string subject)
    {
        var result = $"{greeting}, {subject}!";
        Assert.NotNull(result);
        Assert.True(result.Contains(","));
    }

    [Test]
    [MatrixExclusion(1, 10)]
    public void TestWithExclusion(
        [Matrix(1, 2)] int a,
        [Matrix(10, 20)] int b)
    {
        Assert.False(a == 1 && b == 10, "This combination should have been excluded");
    }

    [Test]
    [MatrixExclusion(1, 10)]
    [MatrixExclusion(2, 20)]
    public void TestWithMultipleExclusions(
        [Matrix(1, 2)] int a,
        [Matrix(10, 20)] int b)
    {
        Assert.False(a == 1 && b == 10, "Combination (1, 10) should have been excluded");
        Assert.False(a == 2 && b == 20, "Combination (2, 20) should have been excluded");
    }

    [Test]
    public void TestBooleanMatrix(
        [Matrix(true, false)] bool flag1,
        [Matrix(true, false)] bool flag2)
    {
        var xor = flag1 ^ flag2;
        Assert.True(xor == (flag1 != flag2));
    }

    [Test]
    public void TestNullableMatrix(
        [Matrix(null, "value")] string? input,
        [Matrix(0, 1)] int multiplier)
    {
        var result = input is null ? "default" : input;
        Assert.NotNull(result);
    }

    [Test]
    [DisplayName("Add {0} + {1}")]
    public void TestCustomDisplayName(
        [Matrix(5, 10)] int x,
        [Matrix(3, 7)] int y)
    {
        Assert.True(x + y > 0);
    }

    [Test]
    [Repeat(2)]
    public void TestMatrixWithRepeat(
        [Matrix(1, 2)] int value,
        [Matrix("a", "b")] string label)
    {
        Assert.True(value > 0);
        Assert.NotNull(label);
    }

    [Test]
    public void TestThreeParameterMatrix(
        [Matrix(1, 2)] int a,
        [Matrix(10, 20)] int b,
        [Matrix(100, 200)] int c)
    {
        var sum = a + b + c;
        Assert.True(sum >= 111);
        Assert.True(sum <= 222);
    }

    [Test]
    public void TestEnumMatrix(
        [Matrix(DayOfWeek.Monday, DayOfWeek.Friday)] DayOfWeek day,
        [Matrix(true, false)] bool isWorkday)
    {
        if (day == DayOfWeek.Monday || day == DayOfWeek.Friday)
        {
            Assert.True(day != DayOfWeek.Saturday && day != DayOfWeek.Sunday);
        }
    }
}
