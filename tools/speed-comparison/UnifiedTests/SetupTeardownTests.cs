namespace UnifiedTests;

[TestClass]
#if XUNIT
public class SetupTeardownTests : IDisposable
#else
public class SetupTeardownTests
#endif
{
#if NEXTUNIT
    [Before(LifecycleScope.Test)]
    public void Setup()
    {
        // Setup operations
        GC.KeepAlive(InitializeTestData());
    }

    [After(LifecycleScope.Test)]
    public void Teardown()
    {
        // Cleanup operations
        CleanupTestData();
    }
#elif TUNIT
    [Before(Test)]
    public void Setup()
    {
        GC.KeepAlive(InitializeTestData());
    }

    [After(Test)]
    public void Teardown()
    {
        CleanupTestData();
    }
#elif XUNIT
    public SetupTeardownTests()
    {
        // Constructor acts as setup in xUnit
        GC.KeepAlive(InitializeTestData());
    }

    public void Dispose()
    {
        // Dispose acts as teardown in xUnit
        CleanupTestData();
    }
#elif NUNIT
    [SetUp]
    public void Setup()
    {
        GC.KeepAlive(InitializeTestData());
    }

    [TearDown]
    public void Teardown()
    {
        CleanupTestData();
    }
#elif MSTEST
    [TestInitialize]
    public void Setup()
    {
        GC.KeepAlive(InitializeTestData());
    }

    [TestCleanup]
    public void Teardown()
    {
        CleanupTestData();
    }
#endif

    [Test]
    public void Test_WithSetupTeardown_001()
    {
        PerformTest(1);
    }

    [Test]
    public void Test_WithSetupTeardown_002()
    {
        PerformTest(2);
    }

    [Test]
    public void Test_WithSetupTeardown_003()
    {
        PerformTest(3);
    }

    [Test]
    public void Test_WithSetupTeardown_004()
    {
        PerformTest(4);
    }

    [Test]
    public void Test_WithSetupTeardown_005()
    {
        PerformTest(5);
    }

    [Test]
    public void Test_WithSetupTeardown_006()
    {
        PerformTest(6);
    }

    [Test]
    public void Test_WithSetupTeardown_007()
    {
        PerformTest(7);
    }

    [Test]
    public void Test_WithSetupTeardown_008()
    {
        PerformTest(8);
    }

    [Test]
    public void Test_WithSetupTeardown_009()
    {
        PerformTest(9);
    }

    [Test]
    public void Test_WithSetupTeardown_010()
    {
        PerformTest(10);
    }

    private object InitializeTestData()
    {
        return new { Value = 42, Name = "Test" };
    }

    private void CleanupTestData()
    {
        // Cleanup logic
    }

    private void PerformTest(int id)
    {
        if (id * 2 is < 2 or > 20)
        {
            throw new InvalidOperationException("Unexpected lifecycle case.");
        }
    }
}
