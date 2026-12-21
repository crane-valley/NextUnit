namespace NextUnit.Core.Tests;

public sealed class AssertionDiagnosticTests
{
    [Test]
    public void FailureFormattingCannotChangeAnAssertionToASkip()
    {
        var item = new Unprintable(1);
        var other = new Unprintable(2);
        Action[] checks =
        [
            () => Assert.Same(item, other),
            () => Assert.Equal(item, other, EqualityComparer<Unprintable>.Default),
            () => Assert.Equal<object?>(null, item),
            () => Assert.NotEqual(item, item),
            () => Assert.Contains(item, new[] { other }),
            () => Assert.DoesNotContain(item, new[] { item }),
            () => Assert.Subset(new[] { item }, new[] { other }),
            () => Assert.Disjoint(new[] { item }, new[] { item }),
            () => Assert.InRange(item, other, other),
            () => Assert.NotInRange(item, item, other)
        ];

        for (var i = 0; i < checks.Length; i++)
        {
            try
            {
                var failure = Assert.Throws<AssertionFailedException>(checks[i]);
                Assert.Contains("<error>", failure.Message, $"Missing diagnostic placeholder in check {i}.");
            }
            catch (TestSkippedException)
            {
                Assert.Fail($"Assertion {i} became a skip while building its diagnostic.");
            }
        }
    }

    private sealed class Unprintable(int number) : IComparable<Unprintable>
    {
        private int Number => number;
        public int CompareTo(Unprintable? other) => number.CompareTo(other?.Number ?? 0);
        public override string ToString() => throw new TestSkippedException("unexpected skip");
    }
}
