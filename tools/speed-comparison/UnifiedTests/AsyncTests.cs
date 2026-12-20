using System.Threading.Tasks;

namespace UnifiedTests;

[TestClass]
public class AsyncTests
{
    [Test]
    public async Task SimpleAsyncTestAsync()
    {
        var result = await ComputeAsync(10);
        var text = await ProcessTextAsync("hello");
        if (result != 100 || text != "HELLO")
        {
            throw new InvalidOperationException("Unexpected async results.");
        }
    }

    [Test]
    public async Task ParallelAsyncOperationsTestAsync()
    {
        var tasks = Enumerable.Range(0, 10)
            .Select(i => ComputeAsync(i))
            .ToArray();

        var results = await Task.WhenAll(tasks);
        var sum = results.Sum();
        if (sum != 285)
        {
            throw new InvalidOperationException("Incorrect async sum.");
        }
    }

    [Test]
    public async Task MultipleAsyncPatternsTestAsync()
    {
        var task1 = ComputeAsync(5);
        var task2 = ProcessTextAsync("world");

        await Task.WhenAll(task1, task2);

        var result1 = await task1;
        var result2 = await task2;
        if (result1 != 25 || result2 != "WORLD")
        {
            throw new InvalidOperationException("Incorrect combined results.");
        }
    }

    private async Task<int> ComputeAsync(int value)
    {
        await Task.Delay(1);
        return value * value;
    }

    private async Task<string> ProcessTextAsync(string text)
    {
        await Task.Delay(1);
        return text.ToUpperInvariant();
    }
}
