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

/// <summary>
/// Source generator that discovers test methods and generates test registration code for the NextUnit framework.
/// </summary>
[Generator]
public sealed class NextUnitGenerator : IIncrementalGenerator
{
    /// <summary>
    /// Initializes the incremental source generator.
    /// </summary>
    /// <param name="context">The initialization context for the generator.</param>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var declarations = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                NextUnitAttributeNames.Test,
                predicate: static (node, _) => IsCandidate(node),
                transform: static (ctx, _) => TransformTestMethod(ctx))
            .Where(static test => test.HasValue)
            .Select(static (test, _) => test!.Value);

        // A line move should regenerate only the small declaration table. The registry and its
        // delegates depend on the method descriptors, never on a source position.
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

        // Projected to a value model before it enters the pipeline: the options provider itself is a
        // new instance on every compilation, so combining it directly would invalidate the source
        // output on every keystroke, while the resolved value compares equal and keeps it cached.
        var registryOptions = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) => (
                GeneratorOptions.ReadMaxTestCasesPerMethod(provider.GlobalOptions),
                GeneratorOptions.ReadRegistryFlags(provider.GlobalOptions)));

        // Collect() compares the batched arrays element-wise, and the descriptors are value models,
        // so an edit that leaves the discovered tests unchanged leaves this input cached.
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

    /// <summary>
    /// Builds the descriptor for one lifecycle attribute kind.
    /// </summary>
    /// <remarks>
    /// [Before] and [After] arrive from separate providers, so a method carrying both yields two
    /// descriptors. Every consumer selects methods by scope, and a scope is only ever filled from
    /// one of the two providers, so the emitted arrays keep their declaration order.
    /// </remarks>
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
        // The shared classifier reports async void as Void because the analyzers report it
        // through AsyncVoidTestAnalyzer instead. The generator cannot emit an awaitable delegate
        // for it, so it rejects the case here before classifying.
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
            // Reported, and then the default cap is applied and the registry emitted anyway. The
            // error already fails the build; emitting nothing on top of it would bury NEXTUNIT014
            // under a CS0246 for every symbol the missing registry was supposed to declare.
            context.ReportDiagnostic(Diagnostic.Create(
                GeneratorDiagnosticDescriptors.TestCaseExpansionLimitOverrideUnusable,
                Location.None,
                unusableValue,
                TestCaseExpansionPolicy.DefaultMaxTestCasesPerMethod));
        }

        // Ordinal ordering by test id keeps the emitted registry stable across compilations,
        // which is what lets the snapshot tests compare generated text byte for byte.
        var allTests = tests
            .OrderBy(descriptor => descriptor.Id, StringComparer.Ordinal)
            .Select((method, index) => emitMetadata ? method.WithMetadataIndex(index) : method)
            .ToImmutableArray();

        // Runs against every discovered test, before the expansion filter drops any of them, so a
        // method that is dropped for being oversized still counts as a resolved [DependsOn] target.
        TestMethodValidator.ValidateDependencies(context, allTests);
        LifecycleMethodValidator.ValidateAll(context, allTests, beforeLifecycle, afterLifecycle);

        var emittableTests = TestCaseExpansionValidator.ValidateAndExpand(
            context, allTests, maxTestCasesPerMethod.Cap);

        TestMethodValidator.ValidateCaseIds(context, emittableTests);

        // The cap the registry carries is the one this compilation actually enforced, so a build that
        // reported NEXTUNIT014 emits the default it fell back to rather than the value it refused.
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

        // The verbatim literal carries whatever newlines this file had when the generator was
        // compiled, which depends on the checkout's line-ending normalization. Normalizing to LF
        // keeps Program.g.cs byte-identical everywhere and matches the registry emitter, so both
        // generated files share one newline convention.
        context.AddSource("Program.g.cs", SourceText.From(NormalizeNewlines(source), Encoding.UTF8));
    }

    private static string NormalizeNewlines(string source) =>
        source.Replace("\r\n", "\n").Replace("\r", "\n");
}
