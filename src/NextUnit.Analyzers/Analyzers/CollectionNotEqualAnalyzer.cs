using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace NextUnit.Analyzers.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CollectionNotEqualAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        [DiagnosticDescriptors.CollectionNotEqual];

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

            var list = start.Compilation.GetTypeByMetadataName("System.Collections.Generic.List`1");
            start.RegisterOperationAction(ctx =>
            {
                var call = (IInvocationOperation)ctx.Operation;
                var method = call.TargetMethod;
                if (method is not { Name: "NotEqual" or "NotSequenceEqual", Arity: 1, Parameters.Length: 3 } ||
                    !SymbolEqualityComparer.Default.Equals(method.ContainingType, assertion))
                {
                    return;
                }

                var type = method.TypeArguments[0];
                var sequence = method.Name == "NotSequenceEqual";
                var element = sequence ? type : GetElementType(type, list);
                if (element is null)
                {
                    return;
                }

                var nested = element is IArrayTypeSymbol || IsList(element, list);
                if (sequence && !nested)
                {
                    return;
                }

                foreach (var argument in call.Arguments)
                {
                    if (argument.Parameter?.Ordinal is 0 or 1 && argument.Value.ConstantValue is { HasValue: true, Value: null })
                    {
                        return;
                    }
                }

                var advice = nested
                    ? "does not compare nested contents. Compare each inner sequence explicitly."
                    : "uses default equality here. Use Assert.NotSequenceEqual for ordered elements or Assert.NotSame for distinct references.";
                ctx.ReportDiagnostic(Diagnostic.Create(
                    DiagnosticDescriptors.CollectionNotEqual, call.Syntax.GetLocation(), method.Name, advice));
            }, OperationKind.Invocation);
        });
    }

    // Custom collections may implement value equality. Only suggest the sequence assertion for
    // types that normally compare by reference and can be passed to IEnumerable<T> directly.
    private static ITypeSymbol? GetElementType(ITypeSymbol type, INamedTypeSymbol? list) => type switch
    {
        IArrayTypeSymbol { IsSZArray: true, ElementType.TypeKind: not (TypeKind.Pointer or TypeKind.FunctionPointer) } array
            => array.ElementType,
        INamedTypeSymbol named when IsList(named, list) => named.TypeArguments[0],
        _ => null
    };

    private static bool IsList(ITypeSymbol type, INamedTypeSymbol? list) =>
        list is not null && SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, list);
}
