namespace NextUnit.SampleTests;

[NotInParallel("execution-priority")]
public class ExecutionPriorityTests
{
    private static readonly List<string> _executionOrder = new();

    [Before(LifecycleScope.Class)]
    public static void ResetExecutionOrder()
    {
        _executionOrder.Clear();
    }

    [Test]
    [ExecutionPriority(100)]
    public void HighPriorityTest()
    {
        _executionOrder.Add(nameof(HighPriorityTest));
    }

    [Test]
    [ExecutionPriority(50)]
    public void MediumPriorityTest()
    {
        _executionOrder.Add(nameof(MediumPriorityTest));
    }

    [Test]
    public void DefaultPriorityTest()
    {
        _executionOrder.Add(nameof(DefaultPriorityTest));
    }

    [Test]
    [ExecutionPriority(-100)]
    public void LowPriorityTest()
    {
        _executionOrder.Add(nameof(LowPriorityTest));
    }

    [Test]
    [ExecutionPriority(-1000)]
    [DependsOn(
        nameof(HighPriorityTest),
        nameof(MediumPriorityTest),
        nameof(DefaultPriorityTest),
        nameof(LowPriorityTest))]
    public void ValidateExecutionOrder()
    {
        Assert.Equal(4, _executionOrder.Count);
        Assert.Equal(nameof(HighPriorityTest), _executionOrder[0]);
        Assert.Equal(nameof(MediumPriorityTest), _executionOrder[1]);
        Assert.Equal(nameof(DefaultPriorityTest), _executionOrder[2]);
        Assert.Equal(nameof(LowPriorityTest), _executionOrder[3]);
    }
}

[ExecutionPriority(50)]
public class ClassLevelPriorityTests
{
    [Test]
    public void InheritsClassPriority()
    {
    }

    [Test]
    [ExecutionPriority(200)]
    public void OverridesClassPriority()
    {
    }
}
