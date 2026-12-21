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

        foreach (var check in checks)
        {
            try
            {
                check();
                Assert.Fail("Expected a comparison to fail.");
            }
            catch (TestSkippedException)
            {
                Assert.Fail("An assertion became a skip while building its diagnostic.");
            }
            catch (AssertionFailedException failure)
            {
                Assert.Contains("<error>", failure.Message);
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
