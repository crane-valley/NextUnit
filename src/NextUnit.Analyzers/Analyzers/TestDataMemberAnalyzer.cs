using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using NextUnit.CodeAnalysis.Shared;
namespace NextUnit.Analyzers.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TestDataMemberAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(
            DiagnosticDescriptors.TestDataMemberNotFound,
            DiagnosticDescriptors.TestDataRowTypeMismatch,
            DiagnosticDescriptors.TestDataMemberUnsupportedAwaitable,
            DiagnosticDescriptors.DataSourceMemberNotAccessible,
            DiagnosticDescriptors.DataSourceCancellationTokenOnSyncSource);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static startContext =>
        {
            var knownDataSourceTypes = KnownDataSourceTypes.Create(startContext.Compilation);
            startContext.RegisterSymbolAction(
                symbolContext => AnalyzeMethod(symbolContext, knownDataSourceTypes),
                SymbolKind.Method);
        });
    }

    private static void AnalyzeMethod(SymbolAnalysisContext context, KnownDataSourceTypes knownDataSourceTypes)
    {
        var method = (IMethodSymbol)context.Symbol;

        // The action also fires for synthesized methods, which can have no location.
        if (method.MethodKind != MethodKind.Ordinary || method.Locations.IsEmpty)
        {
            return;
        }

        var shadowedByParameterSources = ParameterDataSourceSelector.AnyParameterHasDataSource(method);

        foreach (var attribute in method.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() == NextUnitAttributeNames.TestData)
            {
                ValidateMemberReference(
                    context,
                    method,
                    attribute,
                    knownDataSourceTypes,
                    isTestDataSource: true,
                    shadowedByParameterSources);
            }
            else
            {
                ValidateClassDataSourceTypes(context, method, attribute, knownDataSourceTypes);
            }
        }

        foreach (var parameter in method.Parameters)
        {
            foreach (var attribute in parameter.GetAttributes())
            {
                if (attribute.AttributeClass?.ToDisplayString() == NextUnitAttributeNames.ValuesFromMember)
                {
                    ValidateMemberReference(
                        context,
                        method,
                        attribute,
                        knownDataSourceTypes,
                        isTestDataSource: false,
                        shadowedByParameterSources: false);
                }
            }
        }
    }

    private static void ValidateMemberReference(
        SymbolAnalysisContext context,
        IMethodSymbol method,
        AttributeData attribute,
        KnownDataSourceTypes knownDataSourceTypes,
        bool isTestDataSource,
        bool shadowedByParameterSources)
    {
        var constructorArgs = attribute.ConstructorArguments;
        if (constructorArgs.Length == 0)
        {
            return;
        }

        if (constructorArgs[0].Value is not string memberName)
        {
            return;
        }

        INamedTypeSymbol? memberType = null;
        if (constructorArgs.Length > 1 && constructorArgs[1].Value is INamedTypeSymbol specifiedType)
        {
            memberType = specifiedType;
        }

        foreach (var namedArg in attribute.NamedArguments)
        {
            if (namedArg.Key == "MemberType" && namedArg.Value.Value is INamedTypeSymbol namedType)
            {
                memberType = namedType;
            }
        }

        var targetType = memberType ?? method.ContainingType;
        if (targetType is null)
        {
            return;
        }

        var resolved = DataSourceMemberResolver.Resolve(targetType, memberName, knownDataSourceTypes);

        var usableHere = resolved.Symbol is not null &&
            (isTestDataSource ||
                resolved.Symbol is IMethodSymbol { Parameters.Length: 0 } or IPropertySymbol or IFieldSymbol);

        if (!usableHere)
        {
            var location = attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation()
                ?? method.Locations[0];

            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.TestDataMemberNotFound,
                location,
                memberName,
                targetType.Name,
                DescribeShadowedBaseType(targetType, memberName, knownDataSourceTypes, isTestDataSource)));
            return;
        }

        if (resolved.Issue == DataSourceBindingIssue.MemberNotAccessible)
        {
            // A parameter-level source shadows [TestData], so the registry never mentions this member. This holds only
            // while the emitter reads the same partition.
            if (shadowedByParameterSources)
            {
                return;
            }

            ReportDiagnostic(
                context,
                method,
                attribute,
                DiagnosticDescriptors.DataSourceMemberNotAccessible,
                memberName,
                targetType.Name,
                DescribeShadowedBaseType(targetType, memberName, knownDataSourceTypes, isTestDataSource));
            return;
        }

        if (resolved.Issue == DataSourceBindingIssue.CancellationTokenOnSynchronousSource)
        {
            ReportDiagnostic(
                context,
                method,
                attribute,
                DiagnosticDescriptors.DataSourceCancellationTokenOnSyncSource,
                memberName,
                resolved.MemberType!.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
            return;
        }

        if (resolved.Issue == DataSourceBindingIssue.UnsupportedAwaitable)
        {
            ReportDiagnostic(
                context,
                method,
                attribute,
                DiagnosticDescriptors.TestDataMemberUnsupportedAwaitable,
                memberName,
                resolved.MemberType!.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
            return;
        }

        if (isTestDataSource)
        {
            ValidateRowType(
                context,
                method,
                attribute,
                memberName,
                resolved.MemberType,
                knownDataSourceTypes);
        }
    }

    private static string DescribeShadowedBaseType(
        INamedTypeSymbol targetType,
        string memberName,
        KnownDataSourceTypes knownDataSourceTypes,
        bool isTestDataSource)
    {
        var shadowed = DataSourceMemberResolver.FindShadowedDeclaringType(
            targetType,
            memberName,
            knownDataSourceTypes,
            isTestDataSource);

        if (shadowed is null)
        {
            return string.Empty;
        }

        // The typeof operand is fully qualified, because the suggestion is meant to be pasted.
        var readableName = shadowed.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
        var typeOfOperand = shadowed.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        return $". Type '{readableName}' also declares '{memberName}', but only the nearest type " +
            $"declaring that name is used; set MemberType = typeof({typeOfOperand}) to bind it directly";
    }

    private static void ValidateClassDataSourceTypes(
        SymbolAnalysisContext context,
        IMethodSymbol method,
        AttributeData attribute,
        KnownDataSourceTypes knownDataSourceTypes)
    {
        foreach (var sourceType in ClassDataSourceAttributeMatcher.GetClassDataSourceTypes(attribute))
        {
            if (sourceType is not INamedTypeSymbol namedSourceType)
            {
                continue;
            }

            ValidateRowType(
                context,
                method,
                attribute,
                namedSourceType.Name,
                namedSourceType,
                knownDataSourceTypes);
        }
    }

    private static void ValidateRowType(
        SymbolAnalysisContext context,
        IMethodSymbol method,
        AttributeData attribute,
        string sourceName,
        ITypeSymbol? sourceType,
        KnownDataSourceTypes knownDataSourceTypes)
    {
        var classification = knownDataSourceTypes.Classify(sourceType);

        if (classification.Shape == DataSourceShape.UnsupportedAwaitable)
        {
            ReportDiagnostic(
                context,
                method,
                attribute,
                DiagnosticDescriptors.TestDataMemberUnsupportedAwaitable,
                sourceName,
                sourceType!.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
            return;
        }

        var elementType = classification.RowType;
        if (elementType is null)
        {
            return;
        }

        var rowType = UnwrapTestDataRow(elementType);
        if (rowType.SpecialType == SpecialType.System_Object || rowType is IArrayTypeSymbol)
        {
            return;
        }

        var suppliedTypes = rowType is INamedTypeSymbol { IsTupleType: true } tuple
            ? tuple.TupleElements.Select(element => element.Type).ToImmutableArray()
            : ImmutableArray.Create(rowType);
        var targetParameters = method.Parameters
            .Where((parameter, index) =>
                index != method.Parameters.Length - 1 ||
                !WellKnownTypeNames.IsCancellationToken(parameter.Type))
            .ToImmutableArray();

        var isCompatible = suppliedTypes.Length == targetParameters.Length;
        if (isCompatible)
        {
            var compilation = (CSharpCompilation)context.Compilation;
            for (var i = 0; i < suppliedTypes.Length; i++)
            {
                var conversion = compilation.ClassifyConversion(
                    suppliedTypes[i],
                    targetParameters[i].Type);
                if (!conversion.IsImplicit ||
                    conversion.IsUserDefined ||
                    conversion.IsTupleConversion)
                {
                    isCompatible = false;
                    break;
                }
            }
        }

        if (isCompatible)
        {
            return;
        }

        ReportDiagnostic(
            context,
            method,
            attribute,
            DiagnosticDescriptors.TestDataRowTypeMismatch,
            sourceName,
            rowType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
            method.Name);
    }

    private static void ReportDiagnostic(
        SymbolAnalysisContext context,
        IMethodSymbol method,
        AttributeData attribute,
        DiagnosticDescriptor descriptor,
        params object[] messageArguments)
    {
        var location = attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation()
            ?? method.Locations[0];
        context.ReportDiagnostic(Diagnostic.Create(descriptor, location, messageArguments));
    }

    private static ITypeSymbol UnwrapTestDataRow(ITypeSymbol elementType) =>
        KnownDataSourceTypes.IsTestDataRow(elementType)
            ? ((INamedTypeSymbol)elementType).TypeArguments[0]
            : elementType;
}
