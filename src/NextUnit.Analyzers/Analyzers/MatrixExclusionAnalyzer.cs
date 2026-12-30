using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using NextUnit.CodeAnalysis.Shared;
namespace NextUnit.Analyzers.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MatrixExclusionAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DiagnosticDescriptors.MatrixExclusionCountMismatch);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeMethod, SymbolKind.Method);
    }

    private static void AnalyzeMethod(SymbolAnalysisContext context)
    {
        var method = (IMethodSymbol)context.Symbol;

        var matrixParameterCount = method.Parameters
            .Count(p => p.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == NextUnitAttributeNames.Matrix));

        if (matrixParameterCount == 0)
        {
            return;
        }

        foreach (var attribute in method.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() != NextUnitAttributeNames.MatrixExclusion)
            {
                continue;
            }

            if (attribute.ConstructorArguments.IsEmpty)
            {
                continue;
            }

            var valuesArg = attribute.ConstructorArguments[0];
            var exclusionValueCount = valuesArg.Kind == TypedConstantKind.Array
                ? valuesArg.IsNull ? 0 : valuesArg.Values.Length
                : 1;

            if (exclusionValueCount != matrixParameterCount)
            {
                var location = attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation()
                    ?? method.Locations[0];

                context.ReportDiagnostic(Diagnostic.Create(
                    DiagnosticDescriptors.MatrixExclusionCountMismatch,
                    location,
                    exclusionValueCount,
                    matrixParameterCount));
            }
        }
    }
}
