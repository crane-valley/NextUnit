using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using NextUnit.CodeAnalysis.Shared;

namespace NextUnit.Analyzers.Analyzers;

// Which cultures exist depends on the machine that runs the tests, so only impossible names are reported.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CultureNameAnalyzer : DiagnosticAnalyzer
{
    // The empty string would read as the invariant culture, which is valid.
    private const string NullNameDisplay = "<null>";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DiagnosticDescriptors.MalformedCultureName);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(static compilationStart =>
        {
            var culture = compilationStart.Compilation.GetTypeByMetadataName(NextUnitAttributeNames.Culture);
            var uiCulture = compilationStart.Compilation.GetTypeByMetadataName(NextUnitAttributeNames.UICulture);

            if (culture is null && uiCulture is null)
            {
                return;
            }

            compilationStart.RegisterSyntaxNodeAction(
                nodeContext => AnalyzeAttribute(nodeContext, culture, uiCulture),
                SyntaxKind.Attribute);
        });
    }

    private static void AnalyzeAttribute(
        SyntaxNodeAnalysisContext context,
        INamedTypeSymbol? culture,
        INamedTypeSymbol? uiCulture)
    {
        var attribute = (AttributeSyntax)context.Node;

        if (attribute.ArgumentList is null || attribute.ArgumentList.Arguments.Count == 0)
        {
            return;
        }

        var attributeType = context.SemanticModel
            .GetSymbolInfo(attribute, context.CancellationToken).Symbol?.ContainingType;

        // SymbolEqualityComparer treats null as equal to null, so an unresolved attribute would match.
        if (attributeType is null)
        {
            return;
        }

        if (!SymbolEqualityComparer.Default.Equals(attributeType, culture) &&
            !SymbolEqualityComparer.Default.Equals(attributeType, uiCulture))
        {
            return;
        }

        var argument = attribute.ArgumentList.Arguments[0];
        var constant = context.SemanticModel.GetConstantValue(argument.Expression, context.CancellationToken);
        if (!constant.HasValue)
        {
            return;
        }

        // The generated path never constructs the attribute, so its ArgumentNullException never runs.
        if (constant.Value is null)
        {
            Report(context, argument, NullNameDisplay);
            return;
        }

        if (constant.Value is string name && !IsWellFormed(name))
        {
            Report(context, argument, name);
        }
    }

    private static void Report(SyntaxNodeAnalysisContext context, AttributeArgumentSyntax argument, string name) =>
        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.MalformedCultureName,
            argument.GetLocation(),
            name));

    private static bool IsWellFormed(string name)
    {
        if (name.Length == 0)
        {
            return true;
        }

        if (IsSeparator(name[0]) || IsSeparator(name[name.Length - 1]))
        {
            return false;
        }

        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];

            if (IsSeparator(c))
            {
                if (IsSeparator(name[i - 1]))
                {
                    return false;
                }

                continue;
            }

            // ASCII only: the runtime accepts no other letters or digits in a culture name.
            var isAsciiLetterOrDigit =
                (c >= 'a' && c <= 'z') ||
                (c >= 'A' && c <= 'Z') ||
                (c >= '0' && c <= '9');

            if (!isAsciiLetterOrDigit)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSeparator(char c) => c is '-' or '_';
}
