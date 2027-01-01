using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using NextUnit.CodeAnalysis.Shared;

namespace NextUnit.Analyzers.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AssertionTaskAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        [DiagnosticDescriptors.UnobservedAssertionTask];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var assertion = start.Compilation.GetTypeByMetadataName("NextUnit.Assert");
            if (assertion is null)
            {
                return;
            }

            var types = KnownReturnTypes.Create(start.Compilation);
            start.RegisterOperationAction(ctx =>
            {
                var call = (IInvocationOperation)ctx.Operation;
                var method = call.TargetMethod;
                if (method.Name is not ("Throws" or "ThrowsExactly" or "DoesNotThrow" or "RecordException" or "All" or "Collection"
                    or "ThrowsAsync" or "ThrowsExactlyAsync" or "DoesNotThrowAsync" or "RecordExceptionAsync" or "AllAsync") ||
                    !SymbolEqualityComparer.Default.Equals(method.ContainingType, assertion))
                {
                    return;
                }

                var synchronous = !method.Name.EndsWith("Async", StringComparison.Ordinal);
                foreach (var creation in call.Arguments.SelectMany(static argument => Delegates(argument.Value)))
                {
                    var discarded = creation.Target switch
                    {
                        IAnonymousFunctionOperation lambda => (synchronous && lambda.Symbol.IsAsync) ||
                            HasLostTask(lambda.Body, types),
                        IMethodReferenceOperation reference => synchronous
                            ? reference.Method.IsAsync
                            : IsNested(reference.Method.ReturnType, types),
                        _ => false
                    };

                    if (discarded)
                    {
                        ctx.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.UnobservedAssertionTask,
                            creation.Syntax.GetLocation(), method.Name));
                    }
                }
            }, OperationKind.Invocation);
        });
    }

    private static IEnumerable<IDelegateCreationOperation> Delegates(IOperation value) =>
        value is IArrayCreationOperation { Initializer.ElementValues: var inspectors }
            ? inspectors.OfType<IDelegateCreationOperation>()
            : value is IDelegateCreationOperation creation ? [creation] : [];

    private static bool HasLostTask(IOperation operation, KnownReturnTypes types)
    {
        switch (operation)
        {
            case IAnonymousFunctionOperation or ILocalFunctionOperation:
                return false;
            case IExpressionStatementOperation statement:
                if (statement.Operation is IAwaitOperation { Operation: IInvocationOperation call } &&
                    call.TargetMethod.Name == "WhenAny" &&
                    SymbolEqualityComparer.Default.Equals(call.TargetMethod.ContainingType, types.Task))
                {
                    return false;
                }
                return IsTask(statement.Operation.Type, types) && statement.Operation is not IAssignmentOperation;
            case IReturnOperation { ReturnedValue: { } value }:
                while (value is IConversionOperation { IsImplicit: true } conversion)
                {
                    value = conversion.Operand;
                }
                return IsNested(value.Type, types);
        }

        foreach (var child in operation.ChildOperations)
        {
            if (HasLostTask(child, types))
            {
                return true;
            }
        }
        return false;
    }

    private static IEnumerable<INamedTypeSymbol> BaseTypesAndSelf(ITypeSymbol? type)
    {
        var visited = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        for (var current = type as INamedTypeSymbol; current is not null && current.TypeKind != TypeKind.Error;
            current = current.BaseType)
        {
            if (!visited.Add(current.OriginalDefinition))
            {
                yield break;
            }
            yield return current;
        }
    }

    private static bool IsNested(ITypeSymbol? type, KnownReturnTypes types)
    {
        foreach (var current in BaseTypesAndSelf(type))
        {
            if (current.TypeArguments.Length == 1 &&
                (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, types.GenericTask) ||
                 SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, types.GenericValueTask)))
            {
                return IsTask(current.TypeArguments[0], types);
            }
        }
        return false;
    }

    private static bool IsTask(ITypeSymbol? type, KnownReturnTypes types)
    {
        foreach (var current in BaseTypesAndSelf(type))
        {
            if (SymbolEqualityComparer.Default.Equals(current, types.Task) ||
                SymbolEqualityComparer.Default.Equals(current, types.ValueTask) ||
                SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, types.GenericValueTask))
            {
                return true;
            }
        }
        return false;
    }
}
