using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using NextUnit.Generator.Diagnostics;
using NextUnit.Generator.Helpers;
using NextUnit.Generator.Models;

namespace NextUnit.Generator.Validators;

internal static class LifecycleMethodValidator
{
    public static void ValidateAll(
        SourceProductionContext context,
        ImmutableArray<TestMethodDescriptor> tests,
        ImmutableArray<LifecycleMethodDescriptor> beforeLifecycle,
        ImmutableArray<LifecycleMethodDescriptor> afterLifecycle)
    {
        var declaredByType = beforeLifecycle
            .Concat(afterLifecycle)
            .GroupBy(method => method.FullyQualifiedTypeName, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);

        // Keyed on the override chain, because a method name would merge overloads that C# keeps apart.
        var reported = new HashSet<string>(StringComparer.Ordinal);

        foreach (var method in beforeLifecycle)
        {
            ReportDeclaredMethod(context, method, reported);
        }

        foreach (var method in afterLifecycle)
        {
            ReportDeclaredMethod(context, method, reported);
        }

        foreach (var test in tests)
        {
            var declared = declaredByType.TryGetValue(test.FullyQualifiedTypeName, out var methods)
                ? methods
                : new List<LifecycleMethodDescriptor>();
            var lifecycle = TestLifecycleMethods.Create(test.InheritedLifecycleMethods, declared);

            foreach (var scope in LifecycleSelection.PerDescriptorScopes)
            {
                ReportUnreachableSelection(context, lifecycle, isBefore: true, scope, reported);
                ReportUnreachableSelection(context, lifecycle, isBefore: false, scope, reported);
            }

            if (test.UnreachableTypeName is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    GeneratorDiagnosticDescriptors.InheritedTypeNotAccessible,
                    Location.None,
                    test.Id,
                    test.UnreachableTypeName));
            }
        }
    }

    private static bool IsGlobalScope(LifecycleMethodDescriptor method) =>
        method.IsStatic &&
        (method.BeforeScopes.Contains(LifecycleScopeConstants.Assembly) ||
         method.AfterScopes.Contains(LifecycleScopeConstants.Assembly) ||
         method.BeforeScopes.Contains(LifecycleScopeConstants.Session) ||
         method.AfterScopes.Contains(LifecycleScopeConstants.Session));

    // Reported in the declaring assembly: imported metadata leaves the member out, so a consumer never sees it.
    private static void ReportDeclaredMethod(
        SourceProductionContext context,
        LifecycleMethodDescriptor method,
        HashSet<string> reported)
    {
        ReportExplicitInterfaceMethod(context, method, reported);

        if (IsGlobalScope(method))
        {
            ReportUnreachableMethod(context, method, reported);
        }
    }

    private static void ReportExplicitInterfaceMethod(
        SourceProductionContext context,
        LifecycleMethodDescriptor method,
        HashSet<string> reported)
    {
        if (!method.IsExplicitInterfaceImplementation ||
            !IsEmittedScope(method) ||
            !reported.Add(method.OverrideRootId))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            GeneratorDiagnosticDescriptors.LifecycleMethodIsExplicitInterfaceImplementation,
            Location.None,
            method.FullyQualifiedTypeName,
            method.MethodName));
    }

    private static bool IsEmittedScope(LifecycleMethodDescriptor method)
    {
        foreach (var scope in LifecycleSelection.PerDescriptorScopes)
        {
            if (method.BeforeScopes.Contains(scope) || method.AfterScopes.Contains(scope))
            {
                return true;
            }
        }

        return IsGlobalScope(method);
    }

    private static void ReportUnreachableSelection(
        SourceProductionContext context,
        TestLifecycleMethods lifecycle,
        bool isBefore,
        int scope,
        HashSet<string> reported)
    {
        foreach (var method in LifecycleSelection.Select(lifecycle, isBefore, scope))
        {
            ReportUnreachableMethod(context, method, reported);
        }
    }

    private static void ReportUnreachableMethod(
        SourceProductionContext context,
        LifecycleMethodDescriptor method,
        HashSet<string> reported)
    {
        if (method.IsReachable || !reported.Add(method.OverrideRootId))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            GeneratorDiagnosticDescriptors.LifecycleMethodNotAccessible,
            Location.None,
            method.FullyQualifiedTypeName,
            method.MethodName));
    }
}
