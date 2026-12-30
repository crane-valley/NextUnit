using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using NextUnit.CodeAnalysis.Shared;

namespace NextUnit.Analyzers.Analyzers;

// The constructed attributes are distinct types, so AllowMultiple = false does not catch the combination.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ConflictingRetryAttributeAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DiagnosticDescriptors.ConflictingRetryAttributes);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeSymbol, SymbolKind.Method);
        context.RegisterSymbolAction(AnalyzeSymbol, SymbolKind.NamedType);
    }

    private static void AnalyzeSymbol(SymbolAnalysisContext context)
    {
        var seen = false;

        foreach (var attribute in context.Symbol.GetAttributes())
        {
            if (!IsRetry(attribute))
            {
                continue;
            }

            if (!seen)
            {
                seen = true;
                continue;
            }

            var location = attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation()
                ?? context.Symbol.Locations[0];

            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.ConflictingRetryAttributes,
                location,
                context.Symbol.Name));
        }
    }

    private static bool IsRetry(AttributeData attribute) =>
        RetryAttributeMatcher.IsRetry(attribute);
}
