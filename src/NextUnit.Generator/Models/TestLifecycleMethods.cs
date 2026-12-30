namespace NextUnit.Generator.Models;

// Only the class levels are reversed for [After], never the hooks inside one class.
internal sealed class TestLifecycleMethods
{
    private TestLifecycleMethods(
        List<LifecycleMethodDescriptor> baseToDerived,
        List<LifecycleMethodDescriptor> derivedToBase,
        List<string> levelOrder)
    {
        BaseToDerived = baseToDerived;
        DerivedToBase = derivedToBase;
        LevelOrder = levelOrder;
    }

    public List<LifecycleMethodDescriptor> BaseToDerived { get; }

    public List<LifecycleMethodDescriptor> DerivedToBase { get; }

    public List<string> LevelOrder { get; }

    public static TestLifecycleMethods Create(
        EquatableArray<LifecycleMethodDescriptor> inherited,
        List<LifecycleMethodDescriptor> declared)
    {
        var levels = SplitIntoLevels(inherited);
        levels.Add(declared);

        var baseToDerived = new List<LifecycleMethodDescriptor>();
        var levelOrder = new List<string>();
        foreach (var level in levels)
        {
            if (level.Count == 0)
            {
                continue;
            }

            baseToDerived.AddRange(level);
            levelOrder.Add(level[0].InvocationTypeName);
        }

        var derivedToBase = new List<LifecycleMethodDescriptor>();
        for (var i = levels.Count - 1; i >= 0; i--)
        {
            derivedToBase.AddRange(levels[i]);
        }

        return new TestLifecycleMethods(baseToDerived, derivedToBase, levelOrder);
    }

    private static List<List<LifecycleMethodDescriptor>> SplitIntoLevels(
        EquatableArray<LifecycleMethodDescriptor> inherited)
    {
        var levels = new List<List<LifecycleMethodDescriptor>>();

        for (var i = 0; i < inherited.Length; i++)
        {
            var method = inherited[i];
            if (levels.Count == 0 ||
                !string.Equals(levels[levels.Count - 1][0].InvocationTypeName, method.InvocationTypeName, StringComparison.Ordinal))
            {
                levels.Add(new List<LifecycleMethodDescriptor>());
            }

            levels[levels.Count - 1].Add(method);
        }

        return levels;
    }
}
