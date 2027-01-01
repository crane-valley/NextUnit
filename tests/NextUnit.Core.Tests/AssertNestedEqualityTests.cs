using System.Collections;
using System.Collections.Immutable;

namespace NextUnit.Core.Tests;

public class AssertNestedEqualityTests
{
    private static string Failure(Action assertion) =>
        Assert.ThrowsExactly<AssertionFailedException>(assertion).Message.ReplaceLineEndings("\n");

    [Test]
    public void Equal_ComparesInnerArraysAndListsByTheirElements()
    {
        Assert.Equal(new[] { new[] { 1, 2 }, [3] }, new[] { new[] { 1, 2 }, [3] });
        Assert.Equal(new List<byte[]> { new byte[] { 1, 2 } }, new List<byte[]> { new byte[] { 1, 2 } });
        Assert.Equal(new[] { new[] { new[] { "a" } } }, new[] { new[] { new[] { "a" } } });
        Assert.Equal<object>(new[] { new[] { 1, 2 } }, new[] { new List<int> { 1, 2 } });
        Assert.Equal(new[] { ImmutableArray.Create("a", "b") }, new[] { ImmutableArray.Create("a", "b") });
        Assert.Equal(new[] { new ArrayList { 1, null } }, new[] { new ArrayList { 1, null } });
        Assert.Equal(new[] { new[,] { { 1, 2 } } }, new[] { new[,] { { 1, 2 } } });
        Assert.Equal([[1, 2], [3]], Enumerable.Range(1, 3).Chunk(2));
    }

    [Test]
    public void Equal_ReportsThePositionInsideTheInnerSequence()
    {
        int[][] expected = [[1, 2], [3, 4, 5]];

        Assert.Equal(
            "Collection assertion failed:\nExpected count: 2\nActual count:   2\n\nDifferences:\n" +
            "  [1][2]: Expected 5, Actual 6\n\nExpected: [[1, 2], [3, 4, 5]]\nActual:   [[1, 2], [3, 4, 6]]",
            Failure(() => Assert.Equal(expected, [[1, 2], [3, 4, 6]])));
        Assert.Contains("[1][2]: 5 (missing in actual)", Failure(() => Assert.Equal(expected, [[1, 2], [3, 4]])));
        Assert.Contains("[0][2]: MISSING (actual has extra item: 9)", Failure(() => Assert.Equal(expected, [[1, 2, 9], [3, 4, 5]])));
        Assert.Contains("[1]: Expected [3, 4, 5], Actual <null>", Failure(() => Assert.Equal(expected, [[1, 2], null!])));
        Assert.Contains("[0][1]: Expected 0x02, Actual 0xFF", Failure(() => Assert.Equal([new byte[] { 1, 2 }], new List<byte[]> { new byte[] { 1, 255 } })));
        Assert.Contains("[0][0][1]: Expected \"b\", Actual \"c\"", Failure(() =>
            Assert.Equal(new[] { new[] { new[] { "a", "b" } } }, new[] { new[] { new[] { "a", "c" } } })));
        Assert.Equal("custom", Failure(() => Assert.Equal(expected, [[1]], "custom")));
    }

    [Test]
    public void Equal_KeepsInnerSequencesApartThatOnlyEnumerateAlike()
    {
        int[] numbers = [1, 2, 3];
        Assert.Throws<AssertionFailedException>(() => Assert.Equal(numbers.GroupBy(_ => "a"), numbers.GroupBy(_ => "b")));
        Assert.Contains("[0]: Expected Int32[1, 2], Actual Int32[2, 1]", Failure(() =>
            Assert.Equal(new[] { new[,] { { 1, 2 } } }, new[] { new[,] { { 1 }, { 2 } } })));
        Assert.Contains("[0][0]: Expected 1 (Int32), Actual 1 (Int64)", Failure(() =>
            Assert.Equal<object>(new[] { new[] { 1 } }, new[] { new[] { 1L } })));
    }

    [Test]
    public void Equal_RequiresArraysToHaveTheSameShape()
    {
        int[,] grid = { { 1, 2, 3 }, { 4, 5, 6 } };
        Assert.Equal(grid, new[,] { { 1, 2, 3 }, { 4, 5, 6 } });
        Assert.Equal(new int[0, 3], new int[0, 3]);

        Assert.Equal(
            "Collection assertion failed:\nExpected shape: Int32[2, 3]\nActual shape:   Int32[3, 2]",
            Failure(() => Assert.Equal(grid, new[,] { { 1, 2 }, { 3, 4 }, { 5, 6 } })));
        Assert.Contains("Actual shape:   Int32[1, 2, 3]", Failure(() =>
            Assert.Equal<object>(grid, new[, ,] { { { 1, 2, 3 }, { 4, 5, 6 } } })));
        Assert.Contains("Expected shape: Int32[6]", Failure(() => Assert.Equal<object>(new[] { 1, 2, 3, 4, 5, 6 }, grid)));
        Assert.Contains("Expected shape: Int32[0, 3]", Failure(() => Assert.Equal(new int[0, 3], new int[3, 0])));
        Assert.Equal("custom", Failure(() => Assert.Equal(new int[0, 3], new int[3, 0], "custom")));
    }

    [Test]
    public void Equal_ReportsEveryIndexOfAMultidimensionalElement()
    {
        int[,] grid = { { 1, 2, 3 }, { 4, 5, 6 } };
        int[,] changed = { { 1, 2, 3 }, { 4, 9, 6 } };

        Assert.Contains("  [1, 1]: Expected 5, Actual 9", Failure(() => Assert.Equal(grid, changed)));
        Assert.Contains("  [0][1, 1]: Expected 5, Actual 9", Failure(() => Assert.Equal(new[] { grid }, new[] { changed })));
        Assert.Contains("  [1, 0, 1]: Expected 4, Actual 0", Failure(() =>
            Assert.Equal(new[, ,] { { { 1, 2 } }, { { 3, 4 } } }, new[, ,] { { { 1, 2 } }, { { 3, 0 } } })));
        Assert.Contains("  [0, 1][0]: Expected 2, Actual 3", Failure(() =>
            Assert.Equal(new int[,][] { { [1], [2] } }, new int[,][] { { [1], [3] } })));
    }

    [Test]
    public void Equal_EndsOnListsThatContainThemselves()
    {
        var left = new List<object>();
        var right = new List<object>();
        left.Add(left);
        right.Add(right);

        Assert.Contains("Collection assertion failed", Failure(() => Assert.Equal(left, right)));
    }

    [Test]
    public void Equal_ShowsTheBytesAroundTheFirstDifference()
    {
        var expected = Enumerable.Range(0, 300).Select(static value => (byte)value).ToArray();
        var actual = expected.ToArray();
        actual[16] = 0xFF;

        Assert.Equal(
            "Collection assertion failed:\nExpected count: 300\nActual count:   300\n\n" +
            "First difference at index 16 (0x10), bytes in hex:\n" +
            "Expected: ... 08 09 0A 0B 0C 0D 0E 0F [10] 11 12 13 14 15 16 17 18 19 1A 1B 1C 1D 1E 1F ...\n" +
            "Actual:   ... 08 09 0A 0B 0C 0D 0E 0F [FF] 11 12 13 14 15 16 17 18 19 1A 1B 1C 1D 1E 1F ...",
            Failure(() => Assert.Equal(expected, actual)));
        Assert.Contains("Expected: 01 [02]\nActual:   01 [END]", Failure(() => Assert.Equal(new byte[] { 1, 2 }, new byte[] { 1 })));
        Assert.Contains("Expected: [END]\nActual:   [07]", Failure(() => Assert.Equal<object>(Array.Empty<byte>(), new List<byte> { 7 })));
        Assert.Equal("custom", Failure(() => Assert.Equal(expected, actual, "custom")));
    }

    [Test]
    public void Messages_ListTheItemsOfAnArray()
    {
        int[] numbers = [.. Enumerable.Range(1, 12)];
        Assert.Equal("Did not expect: [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, ... (2 more)]", Failure(() => Assert.NotEqual(numbers, numbers)));
        Assert.Equal("Expected: [0x0A]; Actual: <null>", Failure(() => Assert.Equal(new byte[] { 10 }, (byte[]?)null)));
    }
}
