using NextUnit.Generator.Models;

namespace NextUnit.Generator.Helpers;

// The validator shares this, or it could report a hook that the emitter never emits.
internal static class LifecycleSelection
{
    private static readonly List<LifecycleMethodDescriptor> _none = new();

    // The base-most declaration keeps its place, and the virtual call from there runs the override. An
    // unreachable hook keeps its slot too, so the declaration it supersedes is not promoted.
    public static List<LifecycleMethodDescriptor> Select(
        TestLifecycleMethods lifecycleMethods,
        bool isBefore,
        int scope)
    {
        var chosen = new Dictionary<string, LifecycleMethodDescriptor>(StringComparer.Ordinal);

        foreach (var method in lifecycleMethods.BaseToDerived)
        {
            if (!ScopesOf(method, isBefore).Contains(scope))
            {
                continue;
            }

            if (!chosen.ContainsKey(method.OverrideRootId))
            {
                chosen.Add(method.OverrideRootId, method);
            }
        }

        if (chosen.Count == 0)
        {
            return _none;
        }

        var ordered = isBefore ? lifecycleMethods.BaseToDerived : lifecycleMethods.DerivedToBase;
        var selected = new List<LifecycleMethodDescriptor>(chosen.Count);

        foreach (var method in ordered)
        {
            if (chosen.TryGetValue(method.OverrideRootId, out var kept) && ReferenceEquals(kept, method))
            {
                selected.Add(method);
            }
        }

        return selected;
    }

    public static readonly int[] PerDescriptorScopes =
        [LifecycleScopeConstants.Test, LifecycleScopeConstants.Class];

    private static EquatableArray<int> ScopesOf(LifecycleMethodDescriptor method, bool isBefore) =>
        isBefore ? method.BeforeScopes : method.AfterScopes;
}
