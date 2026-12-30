using System.Runtime.CompilerServices;

namespace NextUnit.SampleTests;

public class AsyncDataSourceTests
{
    public static async IAsyncEnumerable<object[]> StreamedAdditionRowsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var row in new[] { new object[] { 2, 3, 5 }, new object[] { 10, 20, 30 } })
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            yield return row;
        }
    }

    [Test]
    [TestData(nameof(StreamedAdditionRowsAsync))]
    public void Add_FromAsyncEnumerable(int a, int b, int expected)
    {
        Assert.Equal(expected, a + b);
    }

    public static async Task<IEnumerable<object[]>> LoadMultiplicationRowsAsync()
    {
        await Task.Yield();
        return [[2, 3, 6], [4, 5, 20]];
    }

    [Test]
    [TestData(nameof(LoadMultiplicationRowsAsync))]
    public void Multiply_FromTaskWrappedCollection(int a, int b, int expected)
    {
        Assert.Equal(expected, a * b);
    }

    public static async IAsyncEnumerable<TestDataRow<(int Value, bool IsEven)>> StreamedTypedRowsAsync()
    {
        await Task.Yield();
        yield return new TestDataRow<(int Value, bool IsEven)>(
            (4, true),
            displayName: "four is even",
            categories: ["AsyncData"]);
        yield return new TestDataRow<(int Value, bool IsEven)>(
            (7, false),
            displayName: "seven is odd",
            tags: ["Streamed"]);
    }

    [Test]
    [TestData(nameof(StreamedTypedRowsAsync))]
    public void Parity_FromAsyncTypedRows(int value, bool isEven)
    {
        Assert.Equal(isEven, value % 2 == 0);
    }

    public static ValueTask<IReadOnlyList<object[]>> SubtractionRows() =>
        new(new object[][] { [9, 4, 5] });

    [Test]
    [TestData(nameof(SubtractionRows))]
    public void Subtract_FromValueTaskWrappedCollection(int a, int b, int expected)
    {
        Assert.Equal(expected, a - b);
    }
}
