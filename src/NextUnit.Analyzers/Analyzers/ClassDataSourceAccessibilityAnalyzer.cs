using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using NextUnit.CodeAnalysis.Shared;

namespace NextUnit.Analyzers.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ClassDataSourceAccessibilityAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DiagnosticDescriptors.ClassDataSourceTypeNotAccessible);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeMethod, SymbolKind.Method);
    }

    private static void AnalyzeMethod(SymbolAnalysisContext context)
    {
        var method = (IMethodSymbol)context.Symbol;

        // The action also fires for synthesized methods, which can have no location.
        if (method.MethodKind != MethodKind.Ordinary || method.Locations.IsEmpty)
        {
            return;
        }

        // The generator starts at [Test], so without it nothing is emitted that could fail.
        if (!HasTestAttribute(method))
        {
            return;
        }

        // A parameter-level source shadows the method-level ones, so the registry never names T. This holds only
        // while RegistryEmitter.EmitDynamicDependencies reads the same partition.
        if (!ParameterDataSourceSelector.AnyParameterHasDataSource(method))
        {
            foreach (var attribute in method.GetAttributes())
            {
                foreach (var sourceType in ClassDataSourceAttributeMatcher.GetClassDataSourceTypes(attribute))
                {
                    ReportIfUnreachable(context, method, attribute, sourceType);
                }
            }
        }

        foreach (var parameter in method.Parameters)
        {
            // A parameter with both [Values] and [ValuesFrom<T>] takes the inline values and never constructs T.
            var selected = ParameterDataSourceSelector.Select(parameter);
            if (selected.Kind != ParameterDataSourceAttributeKind.ValuesFrom ||
                selected.Attribute is not { } attribute)
            {
                continue;
            }

            if (ClassDataSourceAttributeMatcher.GetValuesFromType(attribute) is { } sourceType)
            {
                ReportIfUnreachable(context, method, attribute, sourceType);
            }
        }
    }

    private static bool HasTestAttribute(IMethodSymbol method)
    {
        foreach (var attribute in method.GetAttributes())
        {
            if (attribute.AttributeClass is
                {
                    Arity: 0,
                    ContainingType: null,
                    ContainingNamespace:
                    {
                        Name: NextUnitAttributeNames.Namespace,
                        ContainingNamespace.IsGlobalNamespace: true
                    }
                } attributeClass &&
                attributeClass.Name == NextUnitAttributeNames.SimpleNames.Test)
            {
                return true;
            }
        }

        return false;
    }

    private static void ReportIfUnreachable(
        SymbolAnalysisContext context,
        IMethodSymbol method,
        AttributeData attribute,
        ITypeSymbol sourceType)
    {
        if (GeneratedRegistryAccess.CanReachType(sourceType, context.Compilation.Assembly))
        {
            return;
        }

        var location = attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation()
            ?? method.Locations[0];

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.ClassDataSourceTypeNotAccessible,
            location,
            sourceType.ToDisplayString()));
    }
}
