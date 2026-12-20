namespace NextUnit.SampleTests;

/// <summary>
/// Tests demonstrating parallel execution control.
/// </summary>
public class ParallelTests
{
    private static int _concurrentCount;
    private static readonly object _lock = new();

    [Test]
    public async Task ParallelTest1Async()
    {
        await SimulateWorkAsync();
    }

    [Test]
    public async Task ParallelTest2Async()
    {
        await SimulateWorkAsync();
    }

    [Test]
    public async Task ParallelTest3Async()
    {
        await SimulateWorkAsync();
    }

    private static async Task SimulateWorkAsync()
    {
        lock (_lock)
        {
            _concurrentCount++;
        }

        await Task.Delay(100);

        lock (_lock)
        {
            _concurrentCount--;
        }
    }
}

/// <summary>
/// Tests that must run serially.
/// </summary>
[NotInParallel]
public class SerialTests
{
    private static int _runningTests;

    [Test]
    public async Task SerialTest1Async() => await RunSeriallyAsync();

    [Test]
    public async Task SerialTest2Async() => await RunSeriallyAsync();

    private static async Task RunSeriallyAsync()
    {
        var active = Interlocked.Increment(ref _runningTests);
        try
        {
            Assert.Equal(1, active);
            await Task.Delay(50);
        }
        finally
        {
            Interlocked.Decrement(ref _runningTests);
        }
    }
}

/// <summary>
/// Tests with parallel limit.
/// </summary>
[ParallelLimit(2)]
public class LimitedParallelTests
{
    private static int _runningTests;

    [Test]
    public async Task LimitedTest1Async() => await RunLimitedAsync();

    [Test]
    public async Task LimitedTest2Async() => await RunLimitedAsync();

    [Test]
    public async Task LimitedTest3Async() => await RunLimitedAsync();

    [Test]
    public async Task LimitedTest4Async() => await RunLimitedAsync();

    private static async Task RunLimitedAsync()
    {
        var active = Interlocked.Increment(ref _runningTests);
        try
        {
            Assert.True(active <= 2, $"Expected at most two concurrent tests, got {active}.");
            await Task.Delay(50);
        }
        finally
        {
            Interlocked.Decrement(ref _runningTests);
        }
    }
}
