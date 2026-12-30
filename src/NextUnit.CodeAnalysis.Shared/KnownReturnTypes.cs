using Microsoft.CodeAnalysis;

namespace NextUnit.CodeAnalysis.Shared;

internal readonly struct KnownReturnTypes
{
    private KnownReturnTypes(
        INamedTypeSymbol? task,
        INamedTypeSymbol? genericTask,
        INamedTypeSymbol? valueTask,
        INamedTypeSymbol? genericValueTask)
    {
        Task = task;
        GenericTask = genericTask;
        ValueTask = valueTask;
        GenericValueTask = genericValueTask;
    }

    public INamedTypeSymbol? Task { get; }

    public INamedTypeSymbol? GenericTask { get; }

    public INamedTypeSymbol? ValueTask { get; }

    public INamedTypeSymbol? GenericValueTask { get; }

    public static KnownReturnTypes Create(Compilation compilation) =>
        new(
            compilation.GetTypeByMetadataName(WellKnownTypeNames.Task),
            compilation.GetTypeByMetadataName(WellKnownTypeNames.GenericTask),
            compilation.GetTypeByMetadataName(WellKnownTypeNames.ValueTask),
            compilation.GetTypeByMetadataName(WellKnownTypeNames.GenericValueTask));

    // async void counts as Void here, because AsyncVoidTestAnalyzer already reports it.
    public MethodReturnKind Classify(IMethodSymbol method)
    {
        if (method.ReturnsVoid)
        {
            return MethodReturnKind.Void;
        }

        if (method.ReturnType is not INamedTypeSymbol returnType)
        {
            return MethodReturnKind.Unsupported;
        }

        // The generated delegate awaits one layer. A nested task would lose its inner operation.
        for (var type = returnType; type is not null; type = type.BaseType)
        {
            if (type.TypeArguments.Length == 1 &&
                (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, GenericValueTask) ||
                 SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, GenericTask)) &&
                type.TypeArguments[0] is INamedTypeSymbol result &&
                ((Task is not null && IsTaskType(result, Task)) ||
                 SymbolEqualityComparer.Default.Equals(result, ValueTask) ||
                 SymbolEqualityComparer.Default.Equals(result.OriginalDefinition, GenericValueTask)))
            {
                return MethodReturnKind.Unsupported;
            }
        }

        if (Task is not null && IsTaskType(returnType, Task))
        {
            return MethodReturnKind.Task;
        }

        if ((ValueTask is not null &&
             SymbolEqualityComparer.Default.Equals(returnType, ValueTask)) ||
            (GenericValueTask is not null &&
             SymbolEqualityComparer.Default.Equals(returnType.OriginalDefinition, GenericValueTask)))
        {
            return MethodReturnKind.ValueTask;
        }

        return MethodReturnKind.Unsupported;
    }

    private static bool IsTaskType(INamedTypeSymbol returnType, INamedTypeSymbol taskType)
    {
        for (INamedTypeSymbol? current = returnType; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, taskType))
            {
                return true;
            }
        }

        return false;
    }
}
