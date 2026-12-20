namespace NextUnit.SampleTests;

/// <summary>
/// Tests demonstrating dependency ordering.
/// </summary>
public class DependencyTests
{
    private static bool _testACompleted;
    private static bool _testBCompleted;
    private static int _preparedRows;

    [Before(LifecycleScope.Class)]
    public static void ResetState()
    {
        _testACompleted = false;
        _testBCompleted = false;
        _preparedRows = 0;
    }

    [Test]
    [Arguments(1)]
    [Arguments(2)]
    public void PrepareRow(int row)
    {
        Interlocked.Or(ref _preparedRows, row);
    }

    [Test]
    [DependsOn(nameof(PrepareRow))]
    public void AllRowsAreReady()
    {
        Assert.Equal(3, Volatile.Read(ref _preparedRows));
    }


    [Test]
    public void TestA_Setup()
    {
        _testACompleted = true;
        Assert.True(true);
    }

    [Test]
    [DependsOn(nameof(TestA_Setup))]
    public void TestB_RequiresA()
    {
        Assert.True(_testACompleted, "TestA should have completed before TestB");
        _testBCompleted = true;
    }

    [Test]
    [DependsOn(nameof(TestA_Setup), nameof(TestB_RequiresA))]
    public void TestC_RequiresAandB()
    {
        Assert.True(_testACompleted, "TestA should have completed");
        Assert.True(_testBCompleted, "TestB should have completed");
    }
}
