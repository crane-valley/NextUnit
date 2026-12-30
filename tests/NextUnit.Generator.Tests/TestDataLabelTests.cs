using System.Collections;
using System.Runtime.CompilerServices;
using NextUnit.Internal;

namespace NextUnit.Generator.Tests;

public sealed class TestDataLabelTests
{
    [Theory]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(1025)]
    [InlineData(4097)]
    public void RowsAndReferences_SnapshotDistinctLabelsInFirstSeenOrder(int count)
    {
        string[] expected = ["Label", "label", " Label ", .. Enumerable.Range(3, count - 3).Select(i => $"Label{i}")];
        string[] input = [.. expected, .. expected.Reverse()];
        var row = new TestDataRow<int>(1, categories: input);
        var reference = new TestDataReference<int>("k", "v", NeverLoad, tags: input.Select(x => x));

        input[0] = "changed";
        Assert.Equal(expected, row.Categories);
        Assert.Equal(expected, reference.Tags);
    }

    [Fact]
    public void AlternatingRowSizes_KeepIndependentSnapshots()
    {
        var snapshots = new List<IReadOnlyList<string>>();
        int[] counts = [1025, 9, 1025, 32, 33, 48, 4097, 9];
        foreach (var count in counts)
        {
            var prefix = snapshots.Count;
            var labels = Enumerable.Range(0, count).Select(i => $"{prefix}-{i}").ToArray();
            var row = new TestDataRow<int>(count, categories: labels.Concat(labels));
            snapshots.Add(TestDataRowMetadata.MergeLabels(new[] { labels[0] }, row.Categories));
        }

        for (int i = 0; i < counts.Length; i++)
        {
            Assert.Equal(Enumerable.Range(0, counts[i]).Select(id => $"{i}-{id}").ToArray(), snapshots[i]);
        }
    }

    [Fact]
    public void ConcurrentRows_KeepTheirOwnLabels()
    {
        Parallel.For(0, 64, rowId =>
        {
            var labels = Enumerable.Range(0, 48).Select(i => $"{rowId}-{i}").ToArray();
            var row = new TestDataRow<int>(rowId, tags: labels.Concat(labels));
            var merged = TestDataRowMetadata.MergeLabels(new[] { labels[0] }, row.Tags);

            Assert.Equal(labels, row.Tags);
            Assert.Equal(labels, merged);
        });
    }

    [Fact]
    public void NestedRowConstruction_KeepsEachSetOfLabelsIndependent()
    {
        string[] names = Enumerable.Range(0, 32).Select(i => $"Item{i}").ToArray();
        IEnumerable<string> Labels()
        {
            foreach (var name in names)
            {
                yield return name;
            }
            var nested = new TestDataRow<int>(2, tags: names);
            Assert.Equal(names, nested.Tags);
            yield return names[0];
        }

        var row = new TestDataRow<int>(1, categories: Labels(), tags: names);
        Assert.Equal(names, row.Categories);
        Assert.Equal(names, row.Tags);
    }

    [Fact]
    public void Validation_StopsAtFirstInvalidLabelAndDisposesTheEnumerator()
    {
        var disposed = 0;
        IEnumerable<string> Labels()
        {
            try
            {
                for (int i = 0; i < 10; i++)
                {
                    yield return $"Label{i}";
                }
                yield return "  ";
                throw new InvalidOperationException("Read past invalid label.");
            }
            finally
            {
                disposed++;
            }
        }

        var rowError = Assert.Throws<ArgumentException>(() => new TestDataRow<int>(1, tags: Labels()));
        var referenceError = Assert.Throws<ArgumentException>(() =>
            new TestDataReference<int>("k", "v", NeverLoad, categories: Labels()));

        Assert.Equal("tags", rowError.ParamName);
        Assert.Equal("categories", referenceError.ParamName);
        Assert.Equal(2, disposed);
    }

    [Fact]
    public async Task AsyncRows_MergeLabelsWithoutAliasingRepeatsOrReadingValuesAsync()
    {
        string[] method = ["Base", "Base", "base"];
        string[] extra = ["Base", "a", "b", "c", "d", "e", "f", "g", "h", "base", "h"];
        var row = new TestDataReference<int>("k", "v", NeverLoad, categories: extra, tags: ["Tag", "tag"]);
        async IAsyncEnumerable<object?> Rows([EnumeratorCancellation] CancellationToken token)
        {
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            yield return row;
        }

        var cases = await TestDataExpander.ExpandAsync([new TestDataDescriptor
        {
            BaseId = "Suite.Run",
            MethodName = "Run",
            ParameterTypes = [typeof(int)],
            TestMethodWithArguments = static (_, _, _) => Task.CompletedTask,
            AsyncDataSourceProvider = Rows,
            Categories = method,
            Tags = ["Tag"],
            RepeatCount = 2
        }], TestContext.Current.CancellationToken);

        Assert.Equal(2, cases.Count);
        string[] expected = ["Base", "base", "a", "b", "c", "d", "e", "f", "g", "h"];
        Assert.Equal(expected, cases[0].Categories);
        Assert.Equal(new[] { "Tag", "tag" }, cases[0].Tags);
        ((string[])cases[0].Categories)[0] = "changed";
        ((string[])cases[0].Tags)[0] = "changed";
        Assert.Equal(expected, cases[1].Categories);
        Assert.Equal(new[] { "Tag", "tag" }, cases[1].Tags);
        Assert.Equal("Base", method[0]);
        Assert.Equal("Base", row.Categories[0]);
        Assert.Equal("Tag", row.Tags[0]);
    }

    [Fact]
    public void Merge_EmptyRowKeepsInheritedDuplicates()
    {
        string[] inherited = ["Base", "Base", "base"];

        var result = TestDataRowMetadata.MergeLabels(inherited, []);

        Assert.Same(inherited, result);
        Assert.Equal(new[] { "Base", "Base", "base" }, result);
    }

    [Fact]
    public void Merge_DoesNotRevalidateCustomRowLabels()
    {
        string[] test = ["Base", "Base", "base"];
        string[] row = [null!, null!, " ", "a", "b", "c", "d", "e", "f", "g", null!, " ", "base"];

        var result = TestDataRowMetadata.MergeLabels(test, row);

        Assert.Equal(new[] { "Base", "base", null!, " ", "a", "b", "c", "d", "e", "f", "g" }, result);
    }

    [Theory]
    [InlineData(true, true, "row.Count,test,row")]
    [InlineData(true, false, "test")]
    [InlineData(false, true, "row.Count,row")]
    public void Merge_CustomListsAreEnumeratedInOrderAndOnlyOnce(bool customTest, bool customRow, string expectedVisits)
    {
        var visits = new List<string>();
        IReadOnlyList<string> test = customTest ? new ObservedLabels("test", visits) : new[] { "shared", "test" };
        IReadOnlyList<string> row = customRow ? new ObservedLabels("row", visits) : new[] { "shared", "row" };

        var result = TestDataRowMetadata.MergeLabels(test, row);

        Assert.Equal(new[] { "shared", "test", "row" }, result);
        Assert.Equal(expectedVisits, string.Join(",", visits));
    }

    private sealed class ObservedLabels(string name, List<string> visits) : IReadOnlyList<string>
    {
        public int Count
        {
            get
            {
                visits.Add(name + ".Count");
                return 2;
            }
        }

        public string this[int index] => throw new InvalidOperationException("Unexpected indexing.");

        public IEnumerator<string> GetEnumerator()
        {
            visits.Add(name);
            yield return "shared";
            yield return name;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static ValueTask<TestDataValue<int>?> NeverLoad(string key, string version, CancellationToken token) =>
        throw new InvalidOperationException("Discovery must not read values.");
}
