using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using NextUnit.CodeAnalysis.Shared;
namespace NextUnit.Analyzers.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DependsOnAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DiagnosticDescriptors.DependsOnNotFound);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static startContext =>
        {
            var testMethodsByType =
                new ConcurrentDictionary<INamedTypeSymbol, ImmutableHashSet<string>>(
                    SymbolEqualityComparer.Default);

            startContext.RegisterSymbolAction(methodContext =>
            {
                var method = (IMethodSymbol)methodContext.Symbol;
                var containingType = method.ContainingType;
                if (containingType is null)
                {
                    return;
                }

                AnalyzeMethod(methodContext, containingType, testMethodsByType);
            }, SymbolKind.Method);
        });
    }

    private static ImmutableHashSet<string> GetTestMethodNames(INamedTypeSymbol containingType)
    {
        var builder = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        foreach (var member in containingType.GetMembers())
        {
            if (member is IMethodSymbol method)
            {
                foreach (var attribute in method.GetAttributes())
                {
                    if (attribute.AttributeClass?.ToDisplayString() == NextUnitAttributeNames.Test)
                    {
                        builder.Add(method.Name);
                        break;
                    }
                }
            }
        }

        return builder.ToImmutable();
    }

    private static void AnalyzeMethod(
        SymbolAnalysisContext context,
        INamedTypeSymbol containingType,
        ConcurrentDictionary<INamedTypeSymbol, ImmutableHashSet<string>> testMethodsByType)
    {
        var method = (IMethodSymbol)context.Symbol;
        ImmutableHashSet<string>? testMethodNames = null;

        foreach (var attribute in method.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() != NextUnitAttributeNames.DependsOn)
            {
                continue;
            }

            testMethodNames ??= testMethodsByType.GetOrAdd(
                containingType,
                static type => GetTestMethodNames(type));

            var constructorArgs = attribute.ConstructorArguments;
            if (constructorArgs.Length == 0)
            {
                continue;
            }

            var dependenciesArg = constructorArgs[0];
            ImmutableArray<TypedConstant> dependencies;

            if (dependenciesArg.Kind == TypedConstantKind.Array && !dependenciesArg.Values.IsDefault)
            {
                dependencies = dependenciesArg.Values;
            }
            else if (dependenciesArg.Kind == TypedConstantKind.Primitive && dependenciesArg.Value is string)
            {
                dependencies = ImmutableArray.Create(dependenciesArg);
            }
            else
            {
                continue;
            }

            foreach (var dependency in dependencies)
            {
                if (dependency.Value is not string dependencyName)
                {
                    continue;
                }

                var dotIndex = dependencyName.LastIndexOf('.');
                string methodName;

                if (dotIndex >= 0)
                {
                    var classPart = dependencyName.Substring(0, dotIndex);
                    methodName = dependencyName.Substring(dotIndex + 1);

                    if (!string.Equals(classPart, containingType.Name, StringComparison.Ordinal) &&
                        !classPart.EndsWith("." + containingType.Name, StringComparison.Ordinal))
                    {
                        continue;
                    }
                }
                else
                {
                    methodName = dependencyName;
                }

                if (!testMethodNames.Contains(methodName))
                {
                    var location = attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation()
                        ?? method.Locations[0];

                    context.ReportDiagnostic(Diagnostic.Create(
                        DiagnosticDescriptors.DependsOnNotFound,
                        location,
                        dependencyName,
                        containingType.Name));
                }
            }
        }
    }
}
