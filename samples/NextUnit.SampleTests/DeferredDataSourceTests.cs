using System.Runtime.CompilerServices;

namespace NextUnit.SampleTests;

public class DeferredDataSourceTests
{
    public static IEnumerable<object[]> WideAdditionRows()
    {
        for (var i = 0; i < 4; i++)
        {
            yield return [i, i, i * 2];
        }
    }

    [Test]
    [TestData(nameof(WideAdditionRows), DeferredEnumeration = true)]
    public void Add_FromDeferredSource(int a, int b, int expected)
    {
        Assert.Equal(expected, a + b);
    }

    public static async IAsyncEnumerable<object[]> StreamedDeferredRowsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var row in new[] { new object[] { 6, 2, 3 }, new object[] { 9, 3, 3 } })
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            yield return row;
        }
    }

    [Test]
    [TestData(nameof(StreamedDeferredRowsAsync), DeferredEnumeration = true)]
    public void Divide_FromDeferredAsyncSource(int a, int b, int expected)
    {
        Assert.Equal(expected, a / b);
    }
}
