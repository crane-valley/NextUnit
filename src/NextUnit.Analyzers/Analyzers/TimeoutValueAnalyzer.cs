using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using NextUnit.CodeAnalysis.Shared;
namespace NextUnit.Analyzers.Analyzers;

/// <summary>
/// Analyzer that detects invalid (non-positive) timeout values.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TimeoutValueAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DiagnosticDescriptors.InvalidTimeout);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(static ctx =>
            AnalyzeAttributes(ctx.Symbol, ctx.ReportDiagnostic, ctx.CancellationToken), SymbolKind.Method, SymbolKind.NamedType);
        context.RegisterCompilationAction(static ctx =>
            AnalyzeAttributes(ctx.Compilation.Assembly, ctx.ReportDiagnostic, ctx.CancellationToken));
    }

    private static void AnalyzeAttributes(ISymbol symbol, Action<Diagnostic> report, CancellationToken token)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            if (!NextUnitAttributeNames.MatchesNonGeneric(attribute, NextUnitAttributeNames.SimpleNames.Timeout))
            {
                continue;
            }

            var constructorArgs = attribute.ConstructorArguments;
            if (constructorArgs.Length == 0)
            {
                continue;
            }

            var millisecondsArg = constructorArgs[0];
            if (millisecondsArg.Value is int milliseconds && milliseconds <= 0)
            {
                var location = attribute.ApplicationSyntaxReference?.GetSyntax(token).GetLocation()
                    ?? Location.None;

                report(Diagnostic.Create(
                    DiagnosticDescriptors.InvalidTimeout,
                    location,
                    milliseconds));
            }
        }
    }
}
