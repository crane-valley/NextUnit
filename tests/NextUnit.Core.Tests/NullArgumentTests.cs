namespace NextUnit.Core.Tests;

public class NullArgumentTests
{
    [Test]
    [Arguments(null)]
    public void NullRow_PassesOneNullReference(string? value) => Assert.Null(value);

    [Test]
    [Arguments(null)]
    public void NullRow_PassesOneNullValue(int? value) => Assert.Null(value);

    [Test]
    public void NullRow_IsOneArgument() => Assert.Equal([null], new ArgumentsAttribute(null).Arguments);
}
