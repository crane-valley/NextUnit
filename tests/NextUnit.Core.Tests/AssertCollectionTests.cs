namespace NextUnit.Core.Tests;

public class AssertCollectionTests
{
    [Test]
    public void Contains_ElementPresent_DoesNotThrow()
    {
        Assert.Contains(2, new[] { 1, 2, 3 });
    }

    [Test]
    public void Contains_ElementAbsent_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.Contains(9, new[] { 1, 2, 3 }));
        Assert.Contains("does not contain expected element", ex.Message);
    }

    [Test]
    public void Contains_NullCollection_ThrowsArgumentNull()
    {
        Assert.Throws<ArgumentNullException>(() => Assert.Contains(1, (IEnumerable<int>)null!));
    }

    [Test]
    public void ContainsPredicate_Match_ReturnsFirstMatch()
    {
        var result = Assert.Contains(new[] { 1, 2, 3, 4 }, x => x > 2);
        Assert.Equal(3, result);
    }

    [Test]
    public void ContainsPredicate_NoMatch_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(
            () => Assert.Contains(new[] { 1, 2 }, x => x > 5));
        Assert.Contains("matching the predicate", ex.Message);
    }

    [Test]
    public void DoesNotContain_ElementAbsent_DoesNotThrow()
    {
        Assert.DoesNotContain(9, new[] { 1, 2, 3 });
    }

    [Test]
    public void DoesNotContain_ElementPresent_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(
            () => Assert.DoesNotContain(2, new[] { 1, 2, 3 }));
        Assert.Contains("should not contain element", ex.Message);
    }

    [Test]
    public void DoesNotContainPredicate_NoMatch_DoesNotThrow()
    {
        Assert.DoesNotContain(new[] { 1, 2, 3 }, x => x > 5);
    }

    [Test]
    public void DoesNotContainPredicate_Match_Throws()
    {
        Assert.Throws<AssertionFailedException>(
            () => Assert.DoesNotContain(new[] { 1, 2, 6 }, x => x > 5));
    }

    [Test]
    public void All_AllPass_DoesNotThrow()
    {
        Assert.All(new[] { 2, 4, 6 }, x => Assert.True(x % 2 == 0));
    }

    [Test]
    public void All_OneFails_ThrowsWithFailingIndex()
    {
        var ex = Assert.Throws<AssertionFailedException>(
            () => Assert.All(new[] { 2, 3, 6 }, x => Assert.True(x % 2 == 0)));
        Assert.Contains("Assert.All failed at index 1", ex.Message);
    }

    [Test]
    public void All_NullAction_ThrowsArgumentNull()
    {
        Assert.Throws<ArgumentNullException>(() => Assert.All(new[] { 1 }, (Action<int>)null!));
    }

    [Test]
    public void Single_StopsAtTheSecondItemForLazySequences()
    {
        var visits = 0;
        IEnumerable<int> Values()
        {
            for (var i = 0; i < 5; i++)
            {
                visits++;
                yield return i;
            }
        }

        var failure = Assert.Throws<AssertionFailedException>(() => Assert.Single(Values()));
        Assert.Contains("at least 2 elements", failure.Message);
        Assert.Equal(2, visits);
        visits = 0;
        Assert.Equal("many", Assert.Throws<AssertionFailedException>(() => Assert.Single(Values(), "many")).Message);
        Assert.Equal(2, visits);
    }

    [Test]
    public void Equivalent_PreservesCountDiagnosticWhenAnUnexpectedItemAppearsFirst()
    {
        var failure = Assert.Throws<AssertionFailedException>(() =>
            Assert.Equivalent(Enumerable.Repeat(1, 2), Enumerable.Repeat(2, 3)));
        Assert.Contains("Expected: 2; Actual: 3", failure.Message);
        Assert.Equivalent(new[] { 2, 1, 2 }, new[] { 2, 2, 1 });
    }

    [Test]
    public void Single_OneElement_ReturnsElement()
    {
        Assert.Equal(42, Assert.Single(new[] { 42 }));
    }

    [Test]
    public void Single_Empty_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.Single(Array.Empty<int>()));
        Assert.Contains("empty", ex.Message);
    }

    [Test]
    public void Single_Multiple_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.Single(new[] { 1, 2 }));
        Assert.Contains("2 elements", ex.Message);
    }

    [Test]
    public void SinglePredicate_OneMatch_ReturnsElement()
    {
        Assert.Equal(3, Assert.Single(new[] { 1, 2, 3 }, x => x == 3));
    }

    [Test]
    public void SinglePredicate_NoMatch_Throws()
    {
        Assert.Throws<AssertionFailedException>(() => Assert.Single(new[] { 1, 2 }, x => x == 9));
    }

    [Test]
    public void SinglePredicate_MultipleMatches_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(
            () => Assert.Single(new[] { 4, 5, 6 }, x => x > 4));
        Assert.Contains("multiple elements", ex.Message);
    }

    [Test]
    public void Empty_EmptyCollection_DoesNotThrow()
    {
        Assert.Empty(Array.Empty<int>());
    }

    [Test]
    public void Empty_NonEmptyCollection_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.Empty(new[] { 1 }));
        Assert.Contains("not empty", ex.Message);
    }

    [Test]
    public void NotEmpty_NonEmptyCollection_DoesNotThrow()
    {
        Assert.NotEmpty(new[] { 1 });
    }

    [Test]
    public void NotEmpty_EmptyCollection_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.NotEmpty(Array.Empty<int>()));
        Assert.Contains("empty", ex.Message);
    }

    [Test]
    public void Equivalent_SameElementsDifferentOrder_DoesNotThrow()
    {
        Assert.Equivalent(new[] { 1, 2, 3 }, new[] { 3, 1, 2 });
    }

    [Test]
    public void Equivalent_DifferentCounts_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(
            () => Assert.Equivalent(new[] { 1, 2 }, new[] { 1, 2, 3 }));
        Assert.Contains("different counts", ex.Message);
    }

    [Test]
    public void Equivalent_DifferentElements_Throws()
    {
        Assert.Throws<AssertionFailedException>(
            () => Assert.Equivalent(new[] { 1, 2, 3 }, new[] { 1, 2, 4 }));
    }

    [Test]
    public void Equivalent_DifferentDuplicateCounts_Throws()
    {
        Assert.Throws<AssertionFailedException>(
            () => Assert.Equivalent(new[] { 1, 1, 2 }, new[] { 1, 2, 2 }));
    }

    [Test]
    public void Subset_AllPresent_DoesNotThrow()
    {
        Assert.Subset(new[] { 1, 2 }, new[] { 1, 2, 3 });
    }

    [Test]
    public void Subset_MissingElement_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(
            () => Assert.Subset(new[] { 1, 9 }, new[] { 1, 2, 3 }));
        Assert.Contains("not found in superset", ex.Message);
    }

    [Test]
    public void Disjoint_NoCommonElements_DoesNotThrow()
    {
        Assert.Disjoint(new[] { 1, 2 }, new[] { 3, 4 });
    }

    [Test]
    public void Disjoint_CommonElement_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(
            () => Assert.Disjoint(new[] { 1, 2 }, new[] { 2, 3 }));
        Assert.Contains("common element", ex.Message);
    }

    [Test]
    public void Contains_UsesAComparer()
    {
        string[] names = ["a", "b"];
        Assert.Contains("A", names, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("A", names, StringComparer.Ordinal);

        Assert.Throws<AssertionFailedException>(() => Assert.Contains("c", names, StringComparer.OrdinalIgnoreCase));
        Assert.Throws<AssertionFailedException>(() => Assert.DoesNotContain("B", names, StringComparer.OrdinalIgnoreCase));
    }

    [Test]
    public void Contains_FindsADictionaryKey()
    {
        var ages = new Dictionary<string, int> { ["ann"] = 30 };
        Assert.Equal(30, Assert.Contains("ann", ages));
        Assert.DoesNotContain("bob", ages);

        Assert.Equal("Dictionary does not contain expected key: \"bob\"",
            Assert.Throws<AssertionFailedException>(() => Assert.Contains("bob", ages)).Message);
        Assert.Equal("Dictionary should not contain key: \"ann\"",
            Assert.Throws<AssertionFailedException>(() => Assert.DoesNotContain("ann", ages)).Message);
    }

    [Test]
    public void Distinct_ReportsTheFirstDuplicate()
    {
        Assert.Distinct([1, 2, 3]);
        Assert.Distinct(Array.Empty<string>());

        Assert.Equal("Collection contains a duplicate element: 2",
            Assert.Throws<AssertionFailedException>(() => Assert.Distinct([1, 2, 2, 1])).Message);
        Assert.Throws<AssertionFailedException>(() => Assert.Distinct(new string?[] { null, null }));
    }

    [Test]
    public void Collection_ChecksTheCountAndEachElement()
    {
        Assert.Collection([1, 2], first => Assert.Equal(1, first), second => Assert.Equal(2, second));
        Assert.Collection(Array.Empty<int>());

        Assert.Equal("Collections have different counts. Expected: 1; Actual: 2",
            Assert.Throws<AssertionFailedException>(() => Assert.Collection([1, 2], static _ => { })).Message);
        Assert.Equal("Assert.Collection failed at index 1: Expected: 3; Actual: 2", Assert.Throws<AssertionFailedException>(
            () => Assert.Collection([1, 2], static _ => { }, second => Assert.Equal(3, second))).Message);
    }

    [Test]
    public async Task AllAsync_AwaitsEachCheckAsync()
    {
        var active = 0;
        await Assert.AllAsync([1, 2, 3], async item =>
        {
            Assert.Equal(1, ++active);
            await Task.Yield();
            active--;
        });

        var error = await Assert.ThrowsAsync<AssertionFailedException>(() => Assert.AllAsync([1, 2], async item =>
        {
            await Task.Yield();
            Assert.Equal(1, item);
        }));
        Assert.Equal("Assert.AllAsync failed at index 1: Expected: 1; Actual: 2", error.Message);
        await Assert.ThrowsAsync<ArgumentException>(() => Assert.AllAsync([1], static _ => null!));
    }
}
