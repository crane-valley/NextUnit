using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using NextUnit.CodeAnalysis.Shared;
namespace NextUnit.Analyzers.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MissingTestAttributeAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DiagnosticDescriptors.DataSourceWithoutTest);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeMethod, SymbolKind.Method);
    }

    // This runs on every method, and ToDisplayString or LINQ would allocate each time.
    private static void AnalyzeMethod(SymbolAnalysisContext context)
    {
        var method = (IMethodSymbol)context.Symbol;

        // Synthesized members can report an empty location, and constructors can never carry [Test].
        if (method.MethodKind != MethodKind.Ordinary || method.Locations.IsEmpty)
        {
            return;
        }

        var methodAttributes = method.GetAttributes();
        var parameters = method.Parameters;

        if (methodAttributes.Length == 0 && !AnyParameterHasAttributes(parameters))
        {
            return;
        }

        if (HasTestAttribute(methodAttributes))
        {
            return;
        }

        var dataSourceName = GetDataSourceName(methodAttributes, parameters);
        if (dataSourceName is null)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.DataSourceWithoutTest,
            method.Locations[0],
            method.Name,
            dataSourceName));
    }

    private static bool AnyParameterHasAttributes(ImmutableArray<IParameterSymbol> parameters)
    {
        foreach (var parameter in parameters)
        {
            if (parameter.GetAttributes().Length > 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasTestAttribute(ImmutableArray<AttributeData> methodAttributes)
    {
        foreach (var attribute in methodAttributes)
        {
            if (IsNextUnitAttribute(attribute.AttributeClass, NextUnitAttributeNames.SimpleNames.Test))
            {
                return true;
            }
        }

        return false;
    }

    private static string? GetDataSourceName(
        ImmutableArray<AttributeData> methodAttributes,
        ImmutableArray<IParameterSymbol> parameters)
    {
        foreach (var attribute in methodAttributes)
        {
            var name = GetMethodLevelDataSourceName(attribute.AttributeClass);
            if (name is not null)
            {
                return name;
            }
        }

        foreach (var parameter in parameters)
        {
            foreach (var attribute in parameter.GetAttributes())
            {
                var name = GetParameterLevelDataSourceName(attribute.AttributeClass);
                if (name is not null)
                {
                    return name;
                }
            }
        }

        return null;
    }

    private static string? GetMethodLevelDataSourceName(INamedTypeSymbol? attributeClass)
    {
        if (!IsNextUnitAttribute(attributeClass))
        {
            return null;
        }

        return attributeClass!.Name switch
        {
            NextUnitAttributeNames.SimpleNames.Arguments => "Arguments",
            NextUnitAttributeNames.SimpleNames.KeyedData => "KeyedData",
            NextUnitAttributeNames.SimpleNames.TestData => "TestData",
            NextUnitAttributeNames.SimpleNames.ClassDataSource when attributeClass.IsGenericType => "ClassDataSource",
            _ => null
        };
    }

    private static string? GetParameterLevelDataSourceName(INamedTypeSymbol? attributeClass)
    {
        if (!IsNextUnitAttribute(attributeClass))
        {
            return null;
        }

        return attributeClass!.Name switch
        {
            NextUnitAttributeNames.SimpleNames.Matrix => "Matrix",
            NextUnitAttributeNames.SimpleNames.Values => "Values",
            NextUnitAttributeNames.SimpleNames.ValuesFromMember => "ValuesFromMember",
            NextUnitAttributeNames.SimpleNames.ValuesFrom when attributeClass.IsGenericType => "ValuesFrom",
            _ => null
        };
    }

    private static bool IsNextUnitAttribute(INamedTypeSymbol? attributeClass, string? expectedName = null)
    {
        if (attributeClass is null)
        {
            return false;
        }

        if (expectedName is not null && attributeClass.Name != expectedName)
        {
            return false;
        }

        var containingNamespace = attributeClass.ContainingNamespace;
        return containingNamespace is { Name: NextUnitAttributeNames.Namespace } &&
            containingNamespace.ContainingNamespace?.IsGlobalNamespace == true;
    }
}
