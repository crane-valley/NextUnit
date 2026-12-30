using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using NextUnit.Shared;

namespace NextUnit.Internal;

[EditorBrowsable(EditorBrowsableState.Never)]
public interface IGeneratedTestRegistry
{
    public IReadOnlyList<TestCaseDescriptor> TestCases { get; }

    public IReadOnlyList<TestDataDescriptor> TestDataDescriptors { get; }

    public IReadOnlyList<ClassDataSourceDescriptor> ClassDataSourceDescriptors { get; }

    public IReadOnlyList<CombinedDataSourceDescriptor> CombinedDataSourceDescriptors { get; }

    public LifecycleMethodDelegate[] GlobalBeforeAssemblyMethods { get; }

    public LifecycleMethodDelegate[] GlobalAfterAssemblyMethods { get; }

    public LifecycleMethodDelegate[] GlobalBeforeSessionMethods { get; }

    public LifecycleMethodDelegate[] GlobalAfterSessionMethods { get; }

    // A default implementation, because registries compiled by an earlier NextUnit lack this member.
    public int MaxTestCasesPerMethod => TestCaseExpansionPolicy.DefaultMaxTestCasesPerMethod;
}

[EditorBrowsable(EditorBrowsableState.Never)]
public static class GeneratedTestRegistryStore
{
    private static readonly ConditionalWeakTable<Assembly, IGeneratedTestRegistry> _collectible = new();
    private static object? _current;

    public static IGeneratedTestRegistry? Current
    {
        get
        {
            var current = Volatile.Read(ref _current);
            if (current is WeakReference<Assembly> weak)
            {
                return weak.TryGetTarget(out var assembly) && _collectible.TryGetValue(assembly, out var registry)
                    ? registry : null;
            }
            return (IGeneratedTestRegistry?)current;
        }
    }

    public static void Register(IGeneratedTestRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        var assembly = registry.GetType().Assembly;
        if (assembly.IsCollectible)
        {
            // A weak reference to just the provider could die between the module initializer and discovery.
            _collectible.AddOrUpdate(assembly, registry);
            Volatile.Write(ref _current, new WeakReference<Assembly>(assembly));
            return;
        }
        Volatile.Write(ref _current, registry);
    }
}
