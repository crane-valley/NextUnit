using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using NextUnit.CodeAnalysis.Shared;

namespace NextUnit.Analyzers.Analyzers;

// The value throws while a batch starts and aborts the whole run. -1 is rejected too, because it means
// the processor count and would override a sibling's lower limit.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ParallelLimitValueAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DiagnosticDescriptors.InvalidParallelLimit);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(static compilationStart =>
        {
            var parallelLimit = compilationStart.Compilation
                .GetTypeByMetadataName(NextUnitAttributeNames.ParallelLimit);

            if (parallelLimit is null)
            {
                return;
            }

            compilationStart.RegisterSyntaxNodeAction(
                nodeContext => AnalyzeAttribute(nodeContext, parallelLimit),
                SyntaxKind.Attribute);
        });
    }

    private static void AnalyzeAttribute(SyntaxNodeAnalysisContext context, INamedTypeSymbol parallelLimit)
    {
        var attribute = (AttributeSyntax)context.Node;

        if (attribute.ArgumentList is null || attribute.ArgumentList.Arguments.Count == 0)
        {
            return;
        }

        var attributeType = context.SemanticModel
            .GetSymbolInfo(attribute, context.CancellationToken).Symbol?.ContainingType;

        if (!SymbolEqualityComparer.Default.Equals(attributeType, parallelLimit))
        {
            return;
        }

        var argument = attribute.ArgumentList.Arguments[0];
        var constant = context.SemanticModel.GetConstantValue(argument.Expression, context.CancellationToken);
        var limit = AsInt32(constant.Value);

        if (limit is null or > 0)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.InvalidParallelLimit,
            argument.GetLocation(),
            limit.Value));
    }

    // The constant keeps the type it was written with, so [ParallelLimit((short)0)] arrives as an Int16.
    private static int? AsInt32(object? value) => value switch
    {
        int number => number,
        sbyte number => number,
        byte number => number,
        short number => number,
        ushort number => number,
        char number => number,
        _ => null,
    };
}
