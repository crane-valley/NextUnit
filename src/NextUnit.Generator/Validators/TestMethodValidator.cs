using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using NextUnit.Generator.Diagnostics;
using NextUnit.Generator.Helpers;
using NextUnit.Generator.Models;
using NextUnit.Shared;

namespace NextUnit.Generator.Validators;

/// <summary>
/// Validates test method descriptors and reports diagnostics for common issues.
/// </summary>
internal static class TestMethodValidator
{
    public static bool ValidateDataSources(SourceProductionContext context, TestMethodDescriptor test)
    {
        if (test.HasKeyedData)
        {
            return ValidateKeyedData(context, test);
        }

        ValidateDataSourceConflicts(context, test);
        ValidateMatrixParameters(context, test);
        ValidateClassDataSources(context, test);
        ValidateCombinedParameterSources(context, test);
        return true;
    }

    private static bool ValidateKeyedData(SourceProductionContext context, TestMethodDescriptor test)
    {
        if (test.KeyedSignature != KeyedDataSignature.Valid
            || TestExpansionClassifier.Classify(test) != TestExpansionKind.Regular
            || test.ArgumentSets.Any(static row => row.Key is null))
        {
            Report(context, GeneratorDiagnosticDescriptors.InvalidKeyedDataMethod, test.Id);
            return false;
        }

        if (test.ArgumentSets.Any(static row => !TestDataKey.IsValid(row.Key)))
        {
            Report(context, GeneratorDiagnosticDescriptors.InvalidDataKey, test.Id);
            return false;
        }

        return true;
    }

    // The pipeline models are value objects carrying no syntax references, so no symbol location
    // is available here; every generator diagnostic is reported at Location.None.
    private static void Report(
        SourceProductionContext context,
        DiagnosticDescriptor descriptor,
        params object?[] messageArgs) =>
        context.ReportDiagnostic(Diagnostic.Create(descriptor, Location.None, messageArgs));

    public static void ValidateDependencies(
        SourceProductionContext context,
        ImmutableArray<TestMethodDescriptor> tests)
    {
        if (!tests.Any(static test => !test.Dependencies.IsDefaultOrEmpty))
        {
            return;
        }

        // Each declaration contributes its edges to the same name-based prerequisite.
        var remaining = new Dictionary<string, int>(StringComparer.Ordinal);
        var dependents = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var test in tests)
        {
            remaining[test.Id] = 0;
        }

        foreach (var test in tests)
        {
            foreach (var dependency in test.Dependencies)
            {
                if (!remaining.ContainsKey(dependency))
                {
                    Report(context, GeneratorDiagnosticDescriptors.UnresolvedDependency, test.Id, dependency);
                    continue;
                }

                if (!dependents.TryGetValue(dependency, out var consumers))
                {
                    dependents.Add(dependency, consumers = []);
                }
                consumers.Add(test.Id);
                remaining[test.Id]++;
            }
        }

        // Removing ready methods once leaves cycles and their blocked consumers, the same
        // methods the previous per-root search diagnosed, without enumerating every path.
        var ready = new Queue<string>(remaining.Where(pair => pair.Value == 0).Select(pair => pair.Key));
        while (ready.Count > 0)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (dependents.TryGetValue(ready.Dequeue(), out var consumers))
            {
                foreach (var consumer in consumers)
                {
                    if (--remaining[consumer] == 0)
                    {
                        ready.Enqueue(consumer);
                    }
                }
            }
        }

        foreach (var pair in remaining)
        {
            if (pair.Value > 0)
            {
                Report(context, GeneratorDiagnosticDescriptors.DependencyCycle, pair.Key);
            }
        }
    }

    public static void ValidateCaseIds(SourceProductionContext context, ImmutableArray<EmittableTestMethod> tests)
    {
        // Positional rows collide at index zero. Keyed rows can overlap anywhere in the
        // declaration, even on a single method, so check every key within the method ID.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < tests.Length; i++)
        {
            var test = tests[i].Test;
            var sameAsPrevious = i > 0 && tests[i - 1].Test.Id == test.Id;
            if (!sameAsPrevious)
            {
                seen.Clear();
                if (!test.HasKeyedData && test.TestDataSources.Length < 2
                    && (i + 1 == tests.Length || tests[i + 1].Test.Id != test.Id))
                {
                    continue;
                }
            }

            var suffix = test.RepeatCount.HasValue ? "#0" : "";
            var duplicate = false;
            switch (TestExpansionClassifier.Classify(test))
            {
                case TestExpansionKind.Regular:
                    if (test.HasKeyedData)
                    {
                        foreach (var row in test.ArgumentSets)
                        {
                            duplicate |= !seen.Add(row.GetKeySuffix() + suffix);
                        }
                    }
                    else
                    {
                        duplicate = !seen.Add((test.ArgumentSets.IsDefaultOrEmpty ? "" : "[0]") + suffix);
                    }
                    break;
                case TestExpansionKind.Matrix:
                    duplicate = !tests[i].MatrixCombinations.IsEmpty && !seen.Add("[M0]" + suffix);
                    break;
                case TestExpansionKind.TestData:
                    foreach (var source in test.TestDataSources)
                    {
                        var prefix = $"{source.MemberTypeName ?? test.FullyQualifiedTypeName}.{source.MemberName}";
                        duplicate |= !seen.Add(prefix + "[0]" + suffix);
                        if (source.DeferredEnumeration)
                        {
                            duplicate |= !seen.Add(prefix);
                        }
                    }
                    break;
                case TestExpansionKind.ClassDataSource:
                    duplicate = !seen.Add(":ClassData:" + string.Join("+", test.ClassDataSources.Select(s => s.MetadataName)) + suffix);
                    break;
                case TestExpansionKind.CombinedDataSource:
                    // One empty inline input makes the entire product empty, even with runtime sources.
                    if (!test.CombinedParameterSources.Any(static source =>
                        source.Kind == ParameterDataSourceKind.Inline && source.InlineValues.IsDefaultOrEmpty))
                    {
                        duplicate = !seen.Add(":Combined" + suffix);
                    }
                    break;
            }

            if (duplicate)
            {
                Report(context, GeneratorDiagnosticDescriptors.DuplicateCaseId, test.Id);
            }
        }
    }

    private static void ValidateDataSourceConflicts(SourceProductionContext context, TestMethodDescriptor test)
    {
        // [Arguments] and [TestData] conflict
        if (!test.ArgumentSets.IsDefaultOrEmpty && !test.TestDataSources.IsDefaultOrEmpty)
        {
            Report(context, GeneratorDiagnosticDescriptors.ArgumentsWithTestData, test.Id);
        }

        // [Matrix] and [Arguments] conflict
        if (!test.MatrixParameters.IsDefaultOrEmpty && !test.ArgumentSets.IsDefaultOrEmpty)
        {
            Report(context, GeneratorDiagnosticDescriptors.MatrixWithArguments, test.Id);
        }

        // [Matrix] and [TestData] conflict
        if (!test.MatrixParameters.IsDefaultOrEmpty && !test.TestDataSources.IsDefaultOrEmpty)
        {
            Report(context, GeneratorDiagnosticDescriptors.MatrixWithTestData, test.Id);
        }
    }

    private static void ValidateMatrixParameters(SourceProductionContext context, TestMethodDescriptor test)
    {
        if (test.MatrixParameters.IsDefaultOrEmpty)
        {
            return;
        }

        if (test.MatrixParameters.Length != test.DataParameterCount ||
            test.MatrixParameters.Any(parameter => parameter.ParameterIndex >= test.DataParameterCount))
        {
            Report(
                context,
                GeneratorDiagnosticDescriptors.IncompleteMatrixParameters,
                test.Id,
                test.DataParameterCount,
                test.MatrixParameters.Length);
        }

        // [MatrixExclusion] parameter count validation
        if (!test.MatrixExclusions.IsDefaultOrEmpty)
        {
            foreach (var exclusion in test.MatrixExclusions.Where(e => e.Values.Length != test.MatrixParameters.Length))
            {
                Report(
                    context,
                    GeneratorDiagnosticDescriptors.MatrixExclusionValueCountMismatch,
                    test.Id,
                    exclusion.Values.Length,
                    test.MatrixParameters.Length);
            }
        }
    }

    private static void ValidateClassDataSources(SourceProductionContext context, TestMethodDescriptor test)
    {
        if (test.ClassDataSources.IsDefaultOrEmpty)
        {
            return;
        }

        // Conflict with other data source attributes
        if (!test.ArgumentSets.IsDefaultOrEmpty || !test.TestDataSources.IsDefaultOrEmpty || !test.MatrixParameters.IsDefaultOrEmpty)
        {
            Report(context, GeneratorDiagnosticDescriptors.ClassDataSourceWithOtherSources, test.Id);
        }

        // Keyed sharing requires Key. Not gated on the partition the way NU0022 now is: that rule
        // judges emitted code -- it fires only when the registry names the type, and a shadowed
        // source is named nowhere -- while this one judges the declaration, and SharedType.Keyed
        // without a Key is meaningless however the partition buckets the test. Gating it would also
        // move the error to the moment the user deletes the parameter-level source, which is when
        // they are trying to make the class source work, not when they wrote the mistake.
        foreach (var _ in test.ClassDataSources.Where(s => s.SharedType == SharedTypeConstants.Keyed && string.IsNullOrEmpty(s.Key)))
        {
            Report(context, GeneratorDiagnosticDescriptors.MissingKeyForKeyedClassDataSource, test.Id);
        }
    }

    private static void ValidateCombinedParameterSources(SourceProductionContext context, TestMethodDescriptor test)
    {
        if (test.CombinedParameterSources.IsDefaultOrEmpty)
        {
            return;
        }

        // Conflict with other data source attributes
        if (!test.ArgumentSets.IsDefaultOrEmpty || !test.TestDataSources.IsDefaultOrEmpty ||
            !test.MatrixParameters.IsDefaultOrEmpty || !test.ClassDataSources.IsDefaultOrEmpty)
        {
            Report(context, GeneratorDiagnosticDescriptors.ParameterSourcesWithOtherSources, test.Id);
        }

        if (test.CombinedParameterSources.Length != test.DataParameterCount)
        {
            Report(
                context,
                GeneratorDiagnosticDescriptors.IncompleteParameterDataSources,
                test.Id,
                test.DataParameterCount,
                test.CombinedParameterSources.Length);
        }

        // Keyed sharing requires Key
        foreach (var source in test.CombinedParameterSources.Where(s =>
            s.Kind == ParameterDataSourceKind.Class &&
            s.SharedType == SharedTypeConstants.Keyed &&
            string.IsNullOrEmpty(s.SharedKey)))
        {
            Report(
                context,
                GeneratorDiagnosticDescriptors.MissingKeyForKeyedValuesFrom,
                test.Id,
                source.ParameterName);
        }
    }
}
