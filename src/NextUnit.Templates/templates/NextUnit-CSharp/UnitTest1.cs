namespace NextUnitProjectNamespace;

public class UnitTest1
{
    [global::NextUnit.TestAttribute]
    public void AddsTwoNumbers()
    {
        global::NextUnit.Assert.Equal(4, 2 + 2);
    }
}
