namespace NextUnit.Core.Tests;

public sealed class AssertSequenceInequalityTests
{
    [Test]
    public void DistinguishesElementComparisonFromExistingDefaultEquality()
    {
        int[] left = [1, 2];
        int[] right = [1, 2];
        Assert.Equal(left, right);
        Assert.NotSame(left, right);
        Assert.NotEqual(left, right);
        Assert.Throws<AssertionFailedException>(() => Assert.NotSequenceEqual(left, right));

        var other = new List<int> { 1, 2 };
        var failure = Assert.Throws<AssertionFailedException>(() => Assert.NotSequenceEqual(left, other, "same rows"));
        Assert.Equal("same rows", failure.Message);
        Assert.NotSequenceEqual(left, new[] { 2, 1 });
        Assert.NotSequenceEqual(left, new[] { 1 });
        Assert.NotSequenceEqual(left, new[] { 1, 2, 3 });
    }

    [Test]
    public void DealsWithNullAndEmptySequences()
    {
        Assert.NotSequenceEqual(null, Array.Empty<int>());
        Assert.NotSequenceEqual(Array.Empty<int>(), null);
        var failure = Assert.Throws<AssertionFailedException>(() => Assert.NotSequenceEqual<int>(null, null));
        Assert.Equal("Expected different sequences, but both were null.", failure.Message);
        Assert.Throws<AssertionFailedException>(() => Assert.NotSequenceEqual(Array.Empty<int>(), new List<int>()));
        Assert.Throws<AssertionFailedException>(() =>
            Assert.NotSequenceEqual(new string?[] { null, "b" }, new List<string?> { null, "b" }));
    }

    [Test]
    public void ShortCircuitsAndDisposesBothIteratorsWithoutEnumeratingAnAlias()
    {
        var opened = 0;
        var closed = 0;
        IEnumerable<int> Rows(int first)
        {
            opened++;
            try
            {
                yield return first;
                throw new InvalidOperationException("advanced beyond the first difference");
            }
            finally
            {
                closed++;
            }
        }

        var left = Rows(1);
        Assert.Throws<AssertionFailedException>(() => Assert.NotSequenceEqual(left, left));
        Assert.Equal(0, opened);
        Assert.NotSequenceEqual(left, Rows(2));
        Assert.Equal(2, opened);
        Assert.Equal(2, closed);
        Assert.Throws<InvalidOperationException>(() => Assert.NotSequenceEqual(Rows(1), Rows(1)));
        Assert.Equal(4, closed);
    }
}
