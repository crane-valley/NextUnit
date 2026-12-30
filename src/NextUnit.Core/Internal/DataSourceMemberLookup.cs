using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace NextUnit.Internal;

internal static class DataSourceMemberLookup
{
    private const BindingFlags StaticMemberLookup =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance |
        BindingFlags.FlattenHierarchy;

    public static bool TryReadStaticMember(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)] Type sourceType,
        string memberName,
        out object? value)
    {
        switch (SelectMember(sourceType, CollectCandidates(sourceType, memberName)))
        {
            case MethodInfo method:
                value = method.Invoke(null, null);
                return true;

            case PropertyInfo property:
                value = property.GetValue(null);
                return true;

            case FieldInfo field:
                value = field.GetValue(null);
                return true;

            default:
                value = null;
                return false;
        }
    }

    // The trimmer ignores the MemberTypes mask of GetMember and demands annotations for every member kind.
    private static List<MemberInfo> CollectCandidates(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)] Type sourceType,
        string memberName)
    {
        var candidates = new List<MemberInfo>();

        foreach (var method in sourceType.GetMethods(StaticMemberLookup))
        {
            if (method.Name == memberName)
            {
                candidates.Add(method);
            }
        }

        foreach (var property in sourceType.GetProperties(StaticMemberLookup))
        {
            if (property.Name == memberName)
            {
                candidates.Add(property);
            }
        }

        foreach (var field in sourceType.GetFields(StaticMemberLookup))
        {
            if (field.Name == memberName)
            {
                candidates.Add(field);
            }
        }

        return candidates;
    }

    private static MemberInfo? SelectMember(Type sourceType, List<MemberInfo> candidates)
    {
        if (candidates.Count == 0)
        {
            return null;
        }

        for (Type? level = sourceType; level is not null; level = level.BaseType)
        {
            var declaresName = false;
            MemberInfo? readable = null;

            foreach (var candidate in candidates)
            {
                if (candidate.DeclaringType != level)
                {
                    continue;
                }

                declaresName = true;

                if (candidate is MethodInfo method)
                {
                    if (method.IsStatic &&
                        method.GetParameters().Length == 0 &&
                        !method.IsGenericMethodDefinition)
                    {
                        return method;
                    }
                }
                else if (readable is null && IsStatic(candidate))
                {
                    readable = candidate;
                }
            }

            if (readable is not null)
            {
                return readable;
            }

            // The nearest level that declares the name is the one C# binds. Falling through would read another member.
            if (declaresName)
            {
                return null;
            }
        }

        return null;
    }

    private static bool IsStatic(MemberInfo member) => member switch
    {
        PropertyInfo property => property.GetMethod?.IsStatic == true,
        FieldInfo field => field.IsStatic,
        _ => false
    };
}
