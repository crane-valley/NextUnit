namespace NextUnit.Core.Tests;

/// <summary>
/// Behavioral tests for Assert.Equal and Assert.NotEqual across all overloads,
/// including rich message formatting for strings, collections, and complex objects.
/// </summary>
public class AssertEqualityTests
{
    [Test]
    public void Equal_DiagnosticFormattingCannotSkipAnEstablishedFailure()
    {
        var error = Assert.Throws<AssertionFailedException>(() => Assert.Equal(new[] { new BrokenText() }, new[] { new BrokenText() }));
        Assert.Contains("<error>", error.Message);
    }

    [Test]
    public void Equal_CriticalGetterIsNotConvertedIntoAnAssertion()
    {
        var error = Assert.Throws<System.Reflection.TargetInvocationException>(() => Assert.Equal(new BrokenProperty(), new BrokenProperty()));
        Assert.True(error.InnerException is OutOfMemoryException);
    }

    [Test]
    public void Equal_ListsKeepTheirKnownCounts()
    {
        var error = Assert.Throws<AssertionFailedException>(() => Assert.Equal(new List<int> { 1 }, new List<int> { 2, 3 }));
        Assert.Contains("Expected count: 1", error.Message);
        Assert.Contains("Actual count:   2", error.Message);
    }

    [Test]
    public void Equal_StopsBeforeTheFailingTail()
    {
        static IEnumerable<int> Values()
        {
            yield return 0;
            throw new TestSkippedException();
        }
        Assert.Throws<AssertionFailedException>(() => Assert.Equal(new[] { 1 }.AsEnumerable(), Values()));
    }

    private sealed class BrokenText
    {
        public override string ToString() => throw new TestSkippedException();
    }

    private sealed class BrokenProperty
    {
        public string Value => throw new OutOfMemoryException("synthetic");
    }

    [Test]
    public void Equal_DoesNotReenumerateASequenceToExplainAFailure()
    {
        static IEnumerable<int> Once(int value)
        {
            var visited = false;
            return Iterate();

            IEnumerable<int> Iterate()
            {
                if (visited)
                {
                    throw new InvalidOperationException("Second enumeration");
                }

                visited = true;
                yield return value;
            }
        }

        var failure = Assert.Throws<AssertionFailedException>(() => Assert.Equal(Once(1), Once(2)));
        Assert.Contains("[0]: Expected 1, Actual 2", failure.Message);
        var custom = Assert.Throws<AssertionFailedException>(() => Assert.Equal(Once(1), Once(2), "different"));
        Assert.Equal("different", custom.Message);
        var same = Once(1);
        Assert.Equal(same, same);
    }

    [Test]
    public void Equal_FormatsOnlyDisplayedDifferencesAndCountsTheRest()
    {
        var calls = 0;
        var items = Enumerable.Range(0, 50).Select(_ => new Probe(() => calls++)).ToArray();
        var failure = Assert.Throws<AssertionFailedException>(() => Assert.Equal(items, Array.Empty<Probe>()));
        Assert.Contains("[9]: value (missing in actual)", failure.Message);
        Assert.Contains("... and 40 more differences", failure.Message);
        Assert.Equal(10, calls);
    }

    [Test]
    public void Equal_ReportsNullAndMissingItemsSeparately()
    {
        var failure = Assert.Throws<AssertionFailedException>(() =>
            Assert.Equal(new int?[] { null, 2 }, new int?[] { null, 3, null }));
        Assert.Contains("Expected count: 2", failure.Message);
        Assert.Contains("Actual count:   3", failure.Message);
        Assert.Contains("[1]: Expected 2, Actual 3", failure.Message);
        Assert.Contains("[2]: MISSING (actual has extra item: <null>)", failure.Message);
        Assert.Contains("Expected: [<null>, 2]", failure.Message);
    }

    [Test]
    public void Equal_CustomMessageAvoidsPropertyAccessAndFormatting()
    {
        var calls = 0;
        var first = new Probe(() => calls++);
        var second = new Probe(() => calls++);
        Assert.Equal("custom", Assert.Throws<AssertionFailedException>(() => Assert.Equal(first, second, "custom")).Message);
        Assert.Equal("custom", Assert.Throws<AssertionFailedException>(() => Assert.Equal(new[] { first }, new[] { second }, "custom")).Message);
        Assert.Equal(0, calls);
    }

    [Test]
    public void Equal_PreservesPrimitiveArraySemantics()
    {
        Assert.Equal(new double[] { double.NaN, -0d }, new double[] { double.NaN, 0d });
        Assert.Throws<AssertionFailedException>(() => Assert.Equal<object>(new[] { -1 }, new[] { uint.MaxValue }));
        Assert.Equal<object>(new[] { 1, 2 }, new List<int> { 1, 2 });
    }

    private sealed class Probe(Action read)
    {
        public int Value
        {
            get
            {
                read();
                return 0;
            }
        }

        public override string ToString()
        {
            read();
            return "value";
        }
    }

    private sealed record Point(int X, int Y);

    private sealed class AbsoluteIntComparer : IEqualityComparer<int>
    {
        public bool Equals(int x, int y) => Math.Abs(x) == Math.Abs(y);

        public int GetHashCode(int obj) => Math.Abs(obj);
    }

    [Test]
    public void Equal_EqualIntegers_DoesNotThrow()
    {
        Assert.Equal(5, 5);
    }

    [Test]
    public void Equal_UnequalIntegers_ThrowsWithBothValues()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.Equal(5, 7));
        Assert.Contains("5", ex.Message);
        Assert.Contains("7", ex.Message);
    }

    [Test]
    public void Equal_BothNull_DoesNotThrow()
    {
        Assert.Equal<object?>(null, null);
    }

    [Test]
    public void Equal_EqualStrings_DoesNotThrow()
    {
        Assert.Equal("abc", "abc");
    }

    [Test]
    public void Equal_UnequalStrings_ThrowsWithRichStringDiff()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.Equal("abc", "abd"));
        Assert.Contains("String assertion failed", ex.Message);
        Assert.Contains("First difference at index", ex.Message);
    }

    [Test]
    public void Equal_EqualCollections_DoesNotThrow()
    {
        Assert.Equal(new[] { 1, 2, 3 }, new[] { 1, 2, 3 });
    }

    [Test]
    public void Equal_UnequalCollections_ThrowsWithRichCollectionDiff()
    {
        var ex = Assert.Throws<AssertionFailedException>(
            () => Assert.Equal(new[] { 1, 2, 3 }, new[] { 1, 2, 4 }));
        Assert.Contains("Collection assertion failed", ex.Message);
    }

    [Test]
    public void Equal_DifferentLengthCollections_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(
            () => Assert.Equal(new[] { 1, 2 }, new[] { 1, 2, 3 }));
        Assert.Contains("Collection assertion failed", ex.Message);
    }

    [Test]
    public void Equal_UnequalComplexObjects_ThrowsWithRichObjectDiff()
    {
        var ex = Assert.Throws<AssertionFailedException>(
            () => Assert.Equal(new Point(1, 2), new Point(3, 4)));
        Assert.Contains("Object assertion failed", ex.Message);
    }

    [Test]
    public void Equal_CustomMessageOverridesRichMessage()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.Equal(1, 2, "mismatch happened"));
        Assert.Equal("mismatch happened", ex.Message);
    }

    [Test]
    public void Equal_WithComparer_ConsideredEqual_DoesNotThrow()
    {
        Assert.Equal(-5, 5, new AbsoluteIntComparer());
    }

    [Test]
    public void Equal_WithComparer_NotEqual_Throws()
    {
        var ex = Assert.Throws<AssertionFailedException>(
            () => Assert.Equal(5, 6, new AbsoluteIntComparer()));
        Assert.Contains("Expected", ex.Message);
    }

    [Test]
    public void Equal_WithNullComparer_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => Assert.Equal(1, 1, (IEqualityComparer<int>)null!));
    }

    [Test]
    public void Equal_DoubleWithinPrecision_DoesNotThrow()
    {
        Assert.Equal(1.0, 1.0001, 3);
    }

    [Test]
    public void Equal_DoubleOutsidePrecision_ThrowsWithDifference()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.Equal(1.0, 1.5, 3));
        Assert.Contains("Difference", ex.Message);
    }

    [Test]
    public void Equal_DoubleNegativePrecision_ThrowsArgumentOutOfRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Assert.Equal(1.0, 1.0, -1));
    }

    [Test]
    public void Equal_DoubleNaNEqualsNaN_DoesNotThrow()
    {
        Assert.Equal(double.NaN, double.NaN, 3);
    }

    [Test]
    public void Equal_DoubleNaNVersusNumber_Throws()
    {
        Assert.Throws<AssertionFailedException>(() => Assert.Equal(double.NaN, 1.0, 3));
    }

    [Test]
    public void Equal_DecimalWithinPrecision_DoesNotThrow()
    {
        Assert.Equal(1.0m, 1.001m, 2);
    }

    [Test]
    public void Equal_DecimalOutsidePrecision_ThrowsWithDifference()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.Equal(1.0m, 1.5m, 2));
        Assert.Contains("Difference", ex.Message);
    }

    [Test]
    public void NotEqual_DifferentValues_DoesNotThrow()
    {
        Assert.NotEqual(1, 2);
    }

    [Test]
    public void NotEqual_EqualValues_ThrowsWithActual()
    {
        var ex = Assert.Throws<AssertionFailedException>(() => Assert.NotEqual(3, 3));
        Assert.Contains("3", ex.Message);
    }

    [Test]
    public void NotEqual_DoubleOutsidePrecision_DoesNotThrow()
    {
        Assert.NotEqual(1.0, 1.5, 3);
    }

    [Test]
    public void NotEqual_DoubleWithinPrecision_Throws()
    {
        Assert.Throws<AssertionFailedException>(() => Assert.NotEqual(1.0, 1.0001, 3));
    }

    [Test]
    public void NotEqual_DoubleNegativePrecision_ThrowsArgumentOutOfRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Assert.NotEqual(1.0, 2.0, -1));
    }

    [Test]
    public void NotEqual_DecimalOutsidePrecision_DoesNotThrow()
    {
        Assert.NotEqual(1.0m, 1.5m, 2);
    }

    [Test]
    public void NotEqual_DecimalWithinPrecision_Throws()
    {
        Assert.Throws<AssertionFailedException>(() => Assert.NotEqual(1.0m, 1.001m, 2));
    }
}
