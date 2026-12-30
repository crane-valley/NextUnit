using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using NextUnit.CodeAnalysis.Shared;
namespace NextUnit.Analyzers.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ArgumentsCountAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DiagnosticDescriptors.ArgumentsCountMismatch);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeMethod, SymbolKind.Method);
    }

    private static void AnalyzeMethod(SymbolAnalysisContext context)
    {
        var method = (IMethodSymbol)context.Symbol;

        foreach (var attribute in method.GetAttributes())
        {
            if (!NextUnitAttributeNames.MatchesNonGeneric(attribute, NextUnitAttributeNames.SimpleNames.Arguments))
            {
                continue;
            }

            var constructorArgs = attribute.ConstructorArguments;
            if (constructorArgs.Length == 0)
            {
                continue;
            }

            var argsValue = constructorArgs[0];
            var argumentCount = argsValue.Kind == TypedConstantKind.Array
                ? argsValue.IsNull ? 0 : argsValue.Values.Length
                : 1;

            var parameterCount = method.Parameters.Length;
            if (parameterCount > 0 &&
                WellKnownTypeNames.IsCancellationToken(method.Parameters[parameterCount - 1].Type))
            {
                parameterCount--;
            }

            if (argumentCount != parameterCount)
            {
                var location = attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation()
                    ?? method.Locations[0];

                context.ReportDiagnostic(Diagnostic.Create(
                    DiagnosticDescriptors.ArgumentsCountMismatch,
                    location,
                    method.Name,
                    parameterCount,
                    argumentCount));
            }
        }
    }
}
