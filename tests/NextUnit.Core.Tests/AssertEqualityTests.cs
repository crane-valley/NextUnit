namespace NextUnit.Core.Tests;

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
    public void Equal_MatchingReferenceArraysAvoidPerComparisonBuffers()
    {
        var left = Enumerable.Repeat("item", 128).ToArray();
        var right = left.Cast<object?>().ToArray();
        Assert.Equal<object?[]>(left, right);

        var start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 128; i++)
        {
            Assert.Equal<object?[]>(left, right);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - start;

        Assert.True(allocated < 8_192, $"Allocated {allocated} bytes for 128 matching arrays.");
    }

    [Test]
    public void Equal_CovariantArraysKeepNullAndMissingItemsDistinctAtThePreviewLimit()
    {
        var left = Enumerable.Repeat("item", 10).ToArray();
        var right = left.Cast<object?>().ToArray();
        right[9] = null;

        var error = Assert.Throws<AssertionFailedException>(() => Assert.Equal<object?[]>(left, right));
        Assert.Contains("[9]: Expected \"item\", Actual <null>", error.Message);
        Assert.Contains("Expected: [\"item\",", error.Message);
        Assert.Contains(", <null>]", error.Message);

        var longer = right.Append(null).ToArray();
        error = Assert.Throws<AssertionFailedException>(() => Assert.Equal<object?[]>(left, longer));
        Assert.Contains("[10]: MISSING (actual has extra item: <null>)", error.Message);
        Assert.DoesNotContainSubstring("Expected: [", error.Message);
        error = Assert.Throws<AssertionFailedException>(() => Assert.Equal<object?[]>(longer, left));
        Assert.Contains("[10]: <null> (missing in actual)", error.Message);
        Assert.DoesNotContainSubstring("Actual:   [", error.Message);
    }

    [Test]
    public void Equal_ArrayPreviewKeepsTheItemsObservedBeforeFormatting()
    {
        object?[] left = ["before", null];
        left[1] = new Probe(() => left[0] = "after");
        object?[] right = ["before", null];

        var error = Assert.Throws<AssertionFailedException>(() => Assert.Equal(left, right));

        Assert.Equal("after", left[0]);
        Assert.Contains("Expected: [\"before\", value]", error.Message);
        Assert.Contains("Actual:   [\"before\", <null>]", error.Message);
    }

    [Test]
    public void Equal_StopsPreviewingStreamsAtTheEleventhItemAndDisposesBoth()
    {
        var disposed = 0;
        IEnumerable<string> Stream(string last)
        {
            try
            {
                for (int i = 0; i < 10; i++)
                {
                    yield return "same";
                }
                yield return last;
                throw new InvalidOperationException("Read beyond the difference");
            }
            finally
            {
                disposed++;
            }
        }

        var error = Assert.Throws<AssertionFailedException>(() => Assert.Equal(Stream("left"), Stream("right")));
        Assert.Contains("[10]: Expected \"left\", Actual \"right\"", error.Message);
        Assert.DoesNotContainSubstring("Expected: [", error.Message);
        Assert.Equal(2, disposed);
    }

    [Test]
    public void Equal_MultidimensionalAndMixedSequencesUseEnumerationOrder()
    {
        string?[,] grid = { { "a", null }, { "b", "c" } };
        Assert.Equal<object>(grid, new List<object?> { "a", null, "b", "c" });
        var error = Assert.Throws<AssertionFailedException>(() =>
            Assert.Equal<object>(grid, new string?[,] { { "a", null }, { "changed", "c" } }));
        Assert.Contains("  [1, 0]: Expected \"b\", Actual \"changed\"", error.Message);
        Assert.Contains("Expected: [\"a\", <null>, \"b\", \"c\"]", error.Message);
    }

    [Test]
    public void Equal_PreservesPrimitiveArraySemantics()
    {
        Assert.Equal(new double[] { double.NaN, -0d }, new double[] { double.NaN, 0d });
        Assert.Throws<AssertionFailedException>(() => Assert.Equal<object>(new[] { -1 }, new[] { uint.MaxValue }));
        Assert.Equal<object>(new[] { 1, 2 }, new List<int> { 1, 2 });
    }

    [Test]
    public void Equal_LargePrimitiveSequencesDoNotBoxTheMatchingPrefix()
    {
        var values = Enumerable.Range(0, 10_000).ToArray();
        var left = values.ToList();
        var right = values.ToList();
        Assert.Equal(left, right);
        Assert.Equal<IEnumerable<int>>(values, right);
        var start = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(left, right);
        Assert.Equal<IEnumerable<int>>(values, right);
        right[^1] = -1;
        var error = Assert.Throws<AssertionFailedException>(() => Assert.Equal(left, right));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - start;

        Assert.Contains("[9999]: Expected 9999, Actual -1", error.Message);
        Assert.Contains("Expected count: 10000", error.Message);
        Assert.DoesNotContainSubstring("stopped early", error.Message);
        // Leave room for exception and formatter costs, well below even one box per item.
        Assert.True(allocated < 100_000, $"Allocated {allocated} bytes for matching prefixes.");
    }

    [Test]
    public void Equal_PrimitiveSequencesKeepTheOriginalIndicesAndCounts()
    {
        var values = Enumerable.Range(0, 2_000).ToArray();
        var changed = values.ToArray();
        changed[1022] = -1;
        changed[1023] = -2;
        changed[1024] = -3;
        var error = Assert.Throws<AssertionFailedException>(() => Assert.Equal(values, changed));
        Assert.Contains("[1022]: Expected 1022, Actual -1", error.Message);
        Assert.Contains("[1023]: Expected 1023, Actual -2", error.Message);
        Assert.DoesNotContainSubstring("[1024]", error.Message);
        Assert.Contains("Comparison stopped early", error.Message);

        var list = values[..^1].ToList();
        error = Assert.Throws<AssertionFailedException>(() => Assert.Equal<IEnumerable<int>>(list, values));
        Assert.Contains("[1999]: MISSING (actual has extra item: 1999)", error.Message);
        Assert.Contains("Expected count: 1999", error.Message);
        Assert.Contains("Actual count:   2000", error.Message);
        error = Assert.Throws<AssertionFailedException>(() => Assert.Equal<IEnumerable<int>>(values, list));
        Assert.Contains("[1999]: 1999 (missing in actual)", error.Message);
        Assert.Equal("custom", Assert.Throws<AssertionFailedException>(() => Assert.Equal(values, changed, "custom")).Message);
    }

    [Test]
    public void Equal_OnlyUsesBuiltInElementAndEnumerationSemanticsForExactTypes()
    {
        Assert.Equal<object>(new List<double> { double.NaN, -0d }, new[] { double.NaN, 0d });
        Assert.Throws<AssertionFailedException>(() => Assert.Equal<object>(new List<int> { -1 }, new[] { uint.MaxValue }));
        Assert.Throws<AssertionFailedException>(() => Assert.Equal<object>(new[] { uint.MaxValue }, new List<int> { -1 }));
        Assert.Throws<AssertionFailedException>(() => Assert.Equal(new[] { new TypedOnly(1) }, new[] { new TypedOnly(2) }));
        var derived = new DifferentEnumeration { 1 };
        Assert.Throws<AssertionFailedException>(() => Assert.Equal<object>(derived, new List<int> { 1 }));
        Assert.Equal<object>(new[] { 2 }, derived);
    }

    private readonly struct TypedOnly(int value) : IEquatable<TypedOnly>
    {
        public int Value { get; } = value;
        public bool Equals(TypedOnly other) => true;
    }

    private sealed class DifferentEnumeration : List<int>, System.Collections.IEnumerable
    {
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => new[] { 2 }.GetEnumerator();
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
    public void Equal_DistinguishesNullFromTheLiteralNullMarker()
    {
        var actualNull = Assert.Throws<AssertionFailedException>(() => Assert.Equal<string?>("<null>", null));
        var expectedNull = Assert.Throws<AssertionFailedException>(
            () => Assert.Equal<string?>(null, "<null>", EqualityComparer<string?>.Default));
        Assert.Equal("Expected: \"<null>\"; Actual: <null>", actualNull.Message);
        Assert.Equal("Expected: <null>; Actual: \"<null>\"", expectedNull.Message);
    }

    [Test]
    public void Equal_ShowsTheFirstCharacterAndWhichStringEnded()
    {
        var first = Assert.Throws<AssertionFailedException>(() => Assert.Equal("red", "bed")).Message;
        Assert.Contains("First difference at index 0", first);
        Assert.Contains("Expected: [r]ed (U+0072)", first);
        Assert.Contains("Actual:   [b]ed (U+0062)", first);

        var empty = Assert.Throws<AssertionFailedException>(() => Assert.Equal("", "a")).Message;
        Assert.Contains("Expected: [END]", empty);
        Assert.Contains("Actual:   [a] (U+0061)", empty);
        var prefix = Assert.Throws<AssertionFailedException>(() => Assert.Equal("net10", "net")).Message;
        Assert.Contains("Expected: net[1]0 (U+0031)", prefix);
        Assert.Contains("Actual:   net[END]", prefix);
    }

    [Test]
    public void Equal_DistinguishesInvisibleCharactersAndLiteralEscapes()
    {
        var spaces = Assert.Throws<AssertionFailedException>(
            () => Assert.Equal("Express delivery", "Express\u00A0delivery")).Message;
        Assert.Contains("Expected: Express[ ]delivery (U+0020)", spaces);
        Assert.Contains(@"Actual:   Express[\u00A0]delivery (U+00A0)", spaces);

        var format = Assert.Throws<AssertionFailedException>(
            () => Assert.Equal("ORD-14\u200B7", "ORD-14\u20607")).Message;
        Assert.Contains("First difference at index 6", format);
        Assert.Contains(@"Expected: ORD-14[\u200B]7 (U+200B)", format);
        Assert.Contains(@"Actual:   ORD-14[\u2060]7 (U+2060)", format);
        Assert.False(format.Contains("\u200B", StringComparison.Ordinal));
        Assert.False(format.Contains("\u2060", StringComparison.Ordinal));

        var escaped = Assert.Throws<AssertionFailedException>(
            () => Assert.Equal("a\\n\t\"b", "a\n\t\"b")).Message;
        Assert.Contains("a[\\\\]n\\t\\\"b", escaped);
        Assert.Contains("a[\\n]\\t\\\"b", escaped);
        Assert.False(escaped.Contains("a\n", StringComparison.Ordinal));
        Assert.False(escaped.Contains("\t", StringComparison.Ordinal));
    }

    [Test]
    public void Equal_DistinguishesLiteralEscapesInCollectionItems()
    {
        var text = Assert.Throws<AssertionFailedException>(
            () => Assert.Equal(new[] { @"a\u200Bb" }, new[] { "a\u200Bb" })).Message;
        Assert.Contains("Expected: [\"a\\\\u200Bb\"]", text);
        Assert.Contains("Actual:   [\"a\\u200Bb\"]", text);
        Assert.False(text.Contains("\u200B", StringComparison.Ordinal));
    }

    [Test]
    public void Equal_ShowsVariationSelectorsAndBlankFillersInCollections()
    {
        var text = Assert.Throws<AssertionFailedException>(
            () => Assert.Equal(new[] { "a\uFE0F\u034F" }, new[] { "a\u3164\U000E0100" })).Message;
        Assert.Contains(@"a\uFE0F\u034F", text);
        Assert.Contains(@"a\u3164\U000E0100", text);
    }

    [Test]
    public void Equal_DoesNotWriteRawControlsIntoTextReports()
    {
        var text = Assert.Throws<AssertionFailedException>(
            () => Assert.Equal("\u001B[31mX\0\uFFFE", "\u001B[31mY\u2028\uFFFF")).Message;
        Assert.Contains(@"\u001B[31m[X]\0\uFFFE", text);
        Assert.Contains(@"\u001B[31m[Y]\u2028\uFFFF", text);
        Assert.False(text.Contains("\u001B", StringComparison.Ordinal));
        Assert.False(text.Contains("\0", StringComparison.Ordinal));
        Assert.False(text.Contains("\u2028", StringComparison.Ordinal));
        Assert.Equal(text, System.Xml.XmlConvert.VerifyXmlChars(text));
    }

    [Test]
    public void Equal_HighlightsWholeUnicodeScalarsAtUtf16Offsets()
    {
        var text = Assert.Throws<AssertionFailedException>(
            () => Assert.Equal("注\U0001F600文", "注\U0001F601文")).Message;
        Assert.Contains("First difference at index 2", text);
        Assert.Contains("注[\U0001F600]文", text);
        Assert.Contains("注[\U0001F601]文", text);
        Assert.Contains("U+1F600", text);
        Assert.Contains("U+1F601", text);
        var invalid = Assert.Throws<AssertionFailedException>(
            () => Assert.Equal("x\uD800", "x\uDC00")).Message;
        Assert.Contains(@"x[\uD800]", invalid);
        Assert.Contains(@"x[\uDC00]", invalid);
        _ = new System.Text.UTF8Encoding(false, true).GetBytes(invalid);
    }

    [Test]
    public void Equal_KeepsLongDiagnosticsBoundedAndPreservesCustomText()
    {
        var before = "hidden-start" + "\U0001F600" + new string('p', 19);
        var after = new string('s', 38) + "\U0001F601" + new string('x', 4096) + "hidden-end";
        var text = Assert.Throws<AssertionFailedException>(
            () => Assert.Equal(before + "A" + after, before + "B" + after)).Message;
        Assert.Contains("[A]", text);
        Assert.Contains("[B]", text);
        Assert.False(text.Contains("hidden-start", StringComparison.Ordinal));
        Assert.False(text.Contains("hidden-end", StringComparison.Ordinal));
        Assert.False(text.Contains(@"\uD83D", StringComparison.Ordinal));
        Assert.False(text.Contains(@"\uDE00", StringComparison.Ordinal));
        _ = new System.Text.UTF8Encoding(false, true).GetBytes(text);
        Assert.Equal("custom", Assert.Throws<AssertionFailedException>(
            () => Assert.Equal("a", "b", "custom")).Message);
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

    [Test]
    public void Equal_ComparesSequencesOfDifferentTypes()
    {
        var names = new List<string> { "b", "a" };
        Assert.Equal(["a", "b"], names.Order());
        Assert.Equal(new[] { "a", "b" }, names.Order());
        Assert.Equal(names, new[] { "b", "a" });
        Assert.Equal([], names.Where(static name => name == "c"));
        Assert.Equal("ab", new[] { 'a', 'b' });
        Assert.Equal(new[] { 'a', 'b' }, "ab");

        var error = Assert.Throws<AssertionFailedException>(() => Assert.Equal(["a", "c"], names.Order()));
        Assert.Contains("\"c\"", error.Message);
        Assert.Throws<AssertionFailedException>(() => Assert.Equal(["a"], names.Order()));
        Assert.Throws<AssertionFailedException>(() => Assert.Equal("ab", new[] { 'a', 'c' }));
        Assert.Throws<AssertionFailedException>(() => Assert.Equal(new[] { "a" }, (IEnumerable<string>?)null));
        Assert.Equal("custom", Assert.Throws<AssertionFailedException>(() => Assert.Equal(["x"], names.Order(), "custom")).Message);
    }

    [Test]
    public void Equal_ReadsASingleUseSequenceOnce()
    {
        var reads = 0;
        IEnumerable<int> Numbers()
        {
            reads++;
            yield return 1;
            yield return 2;
        }

        Assert.Equal([1, 2], Numbers());
        Assert.Throws<AssertionFailedException>(() => Assert.Equal([1, 3], Numbers()));
        Assert.Equal(2, reads);
    }

    [Test]
    public void Equal_ComparesElementsWithAComparer()
    {
        string[] expected = ["a", "B"];
        Assert.Equal(expected, new List<string> { "A", "b" }, StringComparer.OrdinalIgnoreCase);
        Assert.Equal((IEnumerable<string>?)null, null, StringComparer.Ordinal);

        Assert.Equal("Sequences differ at index 1.\nExpected: \"B\"\nActual: \"c\"", Assert.Throws<AssertionFailedException>(
            () => Assert.Equal(expected, ["A", "c"], StringComparer.OrdinalIgnoreCase)).Message);
        Assert.Equal("Sequences differ at index 2.\nExpected: <end of sequence>\nActual: \"c\"", Assert.Throws<AssertionFailedException>(
            () => Assert.Equal(expected, ["a", "b", "c"], StringComparer.OrdinalIgnoreCase)).Message);
        Assert.Throws<AssertionFailedException>(() => Assert.Equal(expected, (string[]?)null, StringComparer.Ordinal));
    }

    [Test]
    public void Equal_ComparesTimesWithinATolerance()
    {
        var noon = new DateTime(2027, 1, 1, 12, 0, 0);
        var second = TimeSpan.FromSeconds(1);
        Assert.Equal(noon, noon.AddSeconds(1), second);
        Assert.Equal(new DateTimeOffset(noon, TimeSpan.Zero), new DateTimeOffset(noon.AddHours(9), TimeSpan.FromHours(9)), TimeSpan.Zero);

        Assert.Equal(
            "Expected: 2027-01-01T12:00:00.0000000 (\u00b100:00:01); Actual: 2027-01-01T11:59:58.5000000; Difference: 00:00:01.5000000",
            Assert.Throws<AssertionFailedException>(() => Assert.Equal(noon, noon.AddSeconds(-1.5), second)).Message);
        Assert.Throws<ArgumentOutOfRangeException>(() => Assert.Equal(noon, noon, -second));
    }

    [Test]
    public void NotEqual_UsesAComparer()
    {
        Assert.NotEqual("a", "b", StringComparer.OrdinalIgnoreCase);

        Assert.Equal("Did not expect: \"A\" (equal to \"a\" for the comparer)", Assert.Throws<AssertionFailedException>(
            () => Assert.NotEqual("a", "A", StringComparer.OrdinalIgnoreCase)).Message);
    }
}
