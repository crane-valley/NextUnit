namespace NextUnit.SampleTests;

[Category("FilteringTests")]
public class FilterValidationTests
{
    [Test]
    [Category("Validation")]
    [Tag("Unit")]
    public void CategoryFiltering_IncludesMatchingTests()
    {
        Assert.True(true);
    }

    [Test]
    [Category("Validation")]
    [Tag("Integration")]
    public void CategoryFiltering_IncludesAllMatchingTests()
    {
        Assert.True(true);
    }

    [Test]
    [Tag("Unit")]
    public void TagFiltering_IncludesMatchingTests()
    {
        Assert.True(true);
    }

    [Test]
    [Category("Special")]
    [Tag("Performance")]
    public void MultipleAttributes_WorkCorrectly()
    {
        Assert.True(true);
    }

    [Test]
    public void InheritedCategoryOnly_WorksCorrectly()
    {
        Assert.True(true);
    }
}
