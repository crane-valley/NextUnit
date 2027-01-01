using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using NextUnit.CodeAnalysis.Shared;
using NextUnit.Generator.Diagnostics;
using NextUnit.Generator.Emitters;
using NextUnit.Generator.Helpers;
using NextUnit.Generator.Models;
using NextUnit.Generator.Validators;
using NextUnit.Shared;

namespace NextUnit.Generator;

[Generator]
public sealed class NextUnitGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var declarations = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                NextUnitAttributeNames.Test,
                predicate: static (node, _) => IsCandidate(node),
                transform: static (ctx, _) => TransformTestMethod(ctx))
            .Where(static test => test.HasValue)
            .Select(static (test, _) => test!.Value);

        var projectDirectory = context.AnalyzerConfigOptionsProvider.Select(static (provider, _) =>
            provider.GlobalOptions.TryGetValue("build_property.ProjectDir", out var path)
                ? path
                : string.Empty);
        var metadataEnabled = context.CompilationProvider.Select(static (compilation, _) =>
            compilation.GetTypeByMetadataName("NextUnit.Internal.TestMethodMetadata") is not null)
            .Combine(projectDirectory)
            .Select(static (options, _) => options.Left && !string.IsNullOrEmpty(options.Right));

        // The generator package does not depend on NextUnit.Core, so an older Core may lack the reader.
        var planSupported = context.CompilationProvider.Select(static (compilation, _) =>
            compilation.GetTypeByMetadataName("NextUnit.Internal.GeneratedTestPlan") is not null);
        var testMethods = declarations.Select(static (test, _) => test.Method).Collect()
            .Combine(metadataEnabled)
            .Combine(planSupported);

        var metadata = declarations.Select(static (test, _) => (test.Method.Id, test.Metadata)).Collect()
            .Combine(projectDirectory)
            .Combine(metadataEnabled)
            .Select(static (input, _) => input.Right ? input.Left : default)
            .Combine(planSupported);
        context.RegisterSourceOutput(metadata, static (spc, input) =>
        {
            var ((methods, directory), usePlan) = input;
            if (!methods.IsDefaultOrEmpty)
            {
                // The ordinal must follow the same stable order as EmitRegistry, including overloads.
                var ordered = methods.OrderBy(m => m.Id, StringComparer.Ordinal).Select(m => m.Metadata);
                var source = MethodMetadataEmitter.Emit(ordered.ToImmutableArray(), directory, usePlan);
                spc.AddSource("GeneratedTestMetadata.g.cs", SourceText.From(source, Encoding.UTF8));
            }
        });

        var beforeMethods = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                NextUnitAttributeNames.Before,
                predicate: static (node, _) => IsCandidate(node),
                transform: static (ctx, _) => TransformLifecycleMethod(ctx, isBefore: true))
            .Where(static method => method is not null)
            .Select(static (method, _) => method!);

        var afterMethods = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                NextUnitAttributeNames.After,
                predicate: static (node, _) => IsCandidate(node),
                transform: static (ctx, _) => TransformLifecycleMethod(ctx, isBefore: false))
            .Where(static method => method is not null)
            .Select(static (method, _) => method!);

        var registryOptions = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) => (
                GeneratorOptions.ReadMaxTestCasesPerMethod(provider.GlobalOptions),
                GeneratorOptions.ReadRegistryFlags(provider.GlobalOptions)));

        var combined = testMethods
            .Combine(beforeMethods.Collect())
            .Combine(afterMethods.Collect())
            .Combine(registryOptions);

        context.RegisterSourceOutput(combined, static (spc, source) =>
        {
            var (((((tests, emitMetadata), usePlan), beforeLifecycle), afterLifecycle), (maxTestCases, flags)) = source;
            EmitRegistry(spc, tests, beforeLifecycle, afterLifecycle, maxTestCases, emitMetadata, flags, usePlan);
        });

        var entryPoint = context.CompilationProvider.Select(static (compilation, cancellationToken) =>
        {
            if (compilation.Options.OutputKind is not (OutputKind.ConsoleApplication or OutputKind.WindowsApplication)
                || compilation.GetEntryPoint(cancellationToken) is not null)
            {
                return EntryPoint.None;
            }

            return compilation.GetTypeByMetadataName("NextUnit.Platform.NextUnitApplicationBuilderExtensions") is not null
                && compilation.GetTypeByMetadataName("Microsoft.Testing.Platform.Builder.TestApplication") is not null
                ? EntryPoint.Generate
                : EntryPoint.MissingPlatform;
        });

        context.RegisterSourceOutput(entryPoint, static (spc, action) =>
        {
            if (action == EntryPoint.Generate)
            {
                EmitEntryPoint(spc);
            }
            else if (action == EntryPoint.MissingPlatform)
            {
                spc.ReportDiagnostic(Diagnostic.Create(GeneratorDiagnosticDescriptors.MissingPlatform, Location.None));
            }
        });
    }

    private enum EntryPoint
    {
        None,
        Generate,
        MissingPlatform,
    }

    private static bool IsCandidate(SyntaxNode node)
    {
        return node is MethodDeclarationSyntax { AttributeLists.Count: > 0 };
    }

    private static (TestMethodDescriptor Method, MethodDeclaration Metadata)? TransformTestMethod(
        GeneratorAttributeSyntaxContext context)
    {
        if (context.TargetSymbol is not IMethodSymbol methodSymbol)
        {
            return null;
        }

        var method = TransformMethod(
            methodSymbol,
            KnownReturnTypes.Create(context.SemanticModel.Compilation),
            KnownDataSourceTypes.Create(context.SemanticModel),
            context.SemanticModel);
        var location = ((MethodDeclarationSyntax)context.TargetNode).Identifier.GetLocation().GetLineSpan();
        return (method, new MethodDeclaration(
            methodSymbol,
            location.Path,
            location.StartLinePosition.Line + 1));
    }

    private static TestMethodDescriptor TransformMethod(
        IMethodSymbol methodSymbol,
        KnownReturnTypes knownTypes,
        KnownDataSourceTypes knownDataSourceTypes,
        SemanticModel semanticModel)
    {
        var typeSymbol = methodSymbol.ContainingType;
        var sources = new TestAttributeSources(methodSymbol);
        var fullyQualifiedTypeName = AttributeHelper.GetFullyQualifiedTypeName(typeSymbol);
        var id = AttributeHelper.CreateTestId(methodSymbol);
        var customDisplayName = AttributeHelper.GetCustomDisplayName(methodSymbol);
        var displayName = customDisplayName ?? methodSymbol.Name;
        var displayNameFormatterType = AttributeHelper.GetDisplayNameFormatterType(sources, semanticModel);
        var (notInParallel, constraintKeys) = AttributeHelper.GetNotInParallelInfo(sources);
        var parallelGroup = AttributeHelper.GetParallelGroup(sources);
        var parallelLimit = AttributeHelper.GetParallelLimit(sources);
        var dependencyMetadata = AttributeHelper.GetDependencyMetadata(methodSymbol);
        var (isSkipped, skipReason) = AttributeHelper.GetSkipInfo(methodSymbol);
        var (isExplicit, explicitReason) = AttributeHelper.GetExplicitInfo(sources);
        var (argumentSets, keyedSignature) = DataSourceAttributeReader.GetArgumentSets(methodSymbol);
        var unreachableType = AttributeHelper.GetUnreachableEmittedTypeName(sources, semanticModel);
        var skipCondition = SkipConditionReader.Read(sources, semanticModel, ref unreachableType);
        var testDataSources = DataSourceAttributeReader.GetTestDataSources(methodSymbol, knownDataSourceTypes, ref unreachableType);
        var classDataSources = DataSourceAttributeReader.GetClassDataSources(methodSymbol, knownDataSourceTypes, ref unreachableType);
        var parameters = AttributeHelper.GetParameters(methodSymbol);
        var categories = AttributeHelper.GetCategories(sources);
        var tags = AttributeHelper.GetTags(sources);
        var constructorMetadata = AttributeHelper.GetTestClassConstructorMetadata(typeSymbol);
        var timeoutMs = AttributeHelper.GetTimeout(sources);
        var (retryCount, retryDelayMs, retryPolicyTypeName, isFlaky, flakyReason) = AttributeHelper.GetRetryInfo(sources, semanticModel);
        var repeatCount = AttributeHelper.GetRepeatCount(methodSymbol);
        var matrixParameters = DataSourceAttributeReader.GetMatrixParameters(methodSymbol);
        var matrixExclusions = DataSourceAttributeReader.GetMatrixExclusions(methodSymbol);
        var combinedParameterSources = DataSourceAttributeReader.GetCombinedParameterSources(methodSymbol, knownDataSourceTypes);
        var priority = AttributeHelper.GetExecutionPriority(sources);
        var (cultureName, uiCultureName) = AttributeHelper.GetCultureNames(sources);
        var inheritedLifecycleMethods = LifecycleMethodFactory.CollectInherited(
            typeSymbol, knownTypes, semanticModel);

        return new TestMethodDescriptor(
            id,
            displayName,
            fullyQualifiedTypeName,
            methodSymbol.Name,
            typeSymbol.GetMembers(methodSymbol.Name).Length > 1,
            notInParallel,
            constraintKeys,
            parallelGroup,
            parallelLimit,
            dependencyMetadata.Dependencies,
            dependencyMetadata.DependencyInfos,
            isSkipped,
            skipReason,
            skipCondition,
            isExplicit,
            explicitReason,
            argumentSets,
            keyedSignature,
            testDataSources,
            classDataSources,
            parameters,
            categories,
            tags,
            methodSymbol.IsStatic,
            GetMethodReturnKind(methodSymbol, knownTypes),
            HasTrailingCancellationToken(methodSymbol.Parameters),
            constructorMetadata.Kind,
            constructorMetadata.RequiresTestOutput,
            constructorMetadata.RequiresTestContext,
            timeoutMs,
            retryCount,
            retryDelayMs,
            retryPolicyTypeName,
            isFlaky,
            flakyReason,
            customDisplayName,
            displayNameFormatterType,
            repeatCount,
            matrixParameters,
            matrixExclusions,
            combinedParameterSources,
            priority,
            cultureName,
            uiCultureName,
            inheritedLifecycleMethods,
            unreachableType);
    }

    private static LifecycleMethodDescriptor? TransformLifecycleMethod(
        GeneratorAttributeSyntaxContext context,
        bool isBefore)
    {
        if (context.TargetSymbol is not IMethodSymbol methodSymbol)
        {
            return null;
        }

        return LifecycleMethodFactory.TryCreate(
            methodSymbol,
            AttributeHelper.GetFullyQualifiedTypeName(methodSymbol.ContainingType),
            KnownReturnTypes.Create(context.SemanticModel.Compilation),
            context.SemanticModel,
            isBefore);
    }

    private static MethodReturnKind GetMethodReturnKind(
        IMethodSymbol methodSymbol,
        KnownReturnTypes knownTypes)
    {
        // The shared classifier reports async void as Void because AsyncVoidTestAnalyzer covers it, but
        // no awaitable delegate can be emitted for it.
        if (methodSymbol.IsAsync && methodSymbol.ReturnsVoid)
        {
            return MethodReturnKind.Unsupported;
        }

        return knownTypes.Classify(methodSymbol);
    }

    private static bool HasTrailingCancellationToken(ImmutableArray<IParameterSymbol> parameters) =>
        parameters.Length > 0 &&
        WellKnownTypeNames.IsCancellationToken(parameters[parameters.Length - 1].Type);

    private static void EmitRegistry(
        SourceProductionContext context,
        ImmutableArray<TestMethodDescriptor> tests,
        ImmutableArray<LifecycleMethodDescriptor> beforeLifecycle,
        ImmutableArray<LifecycleMethodDescriptor> afterLifecycle,
        (int Cap, string? UnusableValue) maxTestCasesPerMethod,
        bool emitMetadata,
        (bool GenerateIndex, bool CompactRepeats) flags,
        bool usePlan)
    {
        if (maxTestCasesPerMethod.UnusableValue is { } unusableValue)
        {
            // Emitting nothing would bury NEXTUNIT014 under a CS0246 for every missing symbol.
            context.ReportDiagnostic(Diagnostic.Create(
                GeneratorDiagnosticDescriptors.TestCaseExpansionLimitOverrideUnusable,
                Location.None,
                unusableValue,
                TestCaseExpansionPolicy.DefaultMaxTestCasesPerMethod));
        }

        var allTests = tests
            .OrderBy(descriptor => descriptor.Id, StringComparer.Ordinal)
            .Select((method, index) => emitMetadata ? method.WithMetadataIndex(index) : method)
            .ToImmutableArray();

        // Before the expansion filter, so an oversized method still counts as a [DependsOn] target.
        TestMethodValidator.ValidateDependencies(context, allTests);
        LifecycleMethodValidator.ValidateAll(context, allTests, beforeLifecycle, afterLifecycle);

        var emittableTests = TestCaseExpansionValidator.ValidateAndExpand(
            context, allTests, maxTestCasesPerMethod.Cap);

        TestMethodValidator.ValidateCaseIds(context, emittableTests);

        var source = RegistryEmitter.Emit(
            emittableTests, beforeLifecycle, afterLifecycle, maxTestCasesPerMethod.Cap, flags, usePlan);
        context.AddSource("GeneratedTestRegistry.g.cs", SourceText.From(source, Encoding.UTF8));
    }

    private static void EmitEntryPoint(SourceProductionContext context)
    {
        var source = @"// <auto-generated />
#nullable enable
using System.Threading.Tasks;
using Microsoft.Testing.Platform.Builder;
using NextUnit.Platform;

[global::System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        var builder = await TestApplication.CreateBuilderAsync(args);
        builder.AddNextUnit();
        using var app = await builder.BuildAsync();
        return await app.RunAsync();
    }
}";

        // The literal has the line endings of the checkout that built the generator.
        context.AddSource("Program.g.cs", SourceText.From(NormalizeNewlines(source), Encoding.UTF8));
    }

    private static string NormalizeNewlines(string source) =>
        source.Replace("\r\n", "\n").Replace("\r", "\n");
}
