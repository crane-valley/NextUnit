using System.Collections.Immutable;
using System.Globalization;
using Microsoft.CodeAnalysis;
using NextUnit.Generator.Diagnostics;
using NextUnit.Generator.Helpers;
using NextUnit.Generator.Models;
using NextUnit.Shared;

namespace NextUnit.Generator.Validators;

// Decided from the lengths alone, because building the product is what exhausts the generator.
internal static class TestCaseExpansionValidator
{
    public static ImmutableArray<EmittableTestMethod> ValidateAndExpand(
        SourceProductionContext context,
        ImmutableArray<TestMethodDescriptor> tests,
        int maxTestCasesPerMethod)
    {
        var withinLimit = ImmutableArray.CreateBuilder<EmittableTestMethod>(tests.Length);

        foreach (var test in tests)
        {
            if (!TestMethodValidator.ValidateDataSources(context, test))
            {
                continue;
            }

            var projected = ProjectTestCaseCount(test, maxTestCasesPerMethod, out var matrixCombinations);

            if (projected > maxTestCasesPerMethod)
            {
                // A saturated projection is a bound, not a count that anyone wrote.
                var countText = projected == long.MaxValue
                    ? $"more than {maxTestCasesPerMethod}"
                    : projected.ToString(CultureInfo.InvariantCulture);

                context.ReportDiagnostic(Diagnostic.Create(
                    GeneratorDiagnosticDescriptors.TestCaseExpansionLimitExceeded,
                    Location.None,
                    test.Id,
                    countText,
                    maxTestCasesPerMethod));
                continue;
            }

            withinLimit.Add(new EmittableTestMethod(test, matrixCombinations, checked((int)projected)));
        }

        return withinLimit.ToImmutable();
    }

    private static long ProjectTestCaseCount(
        TestMethodDescriptor test,
        int maxTestCasesPerMethod,
        out ImmutableArray<EquatableArray<ConstantValue>> matrixCombinations)
    {
        matrixCombinations = ImmutableArray<EquatableArray<ConstantValue>>.Empty;

        switch (TestExpansionClassifier.Classify(test))
        {
            case TestExpansionKind.CombinedDataSource:
                return ProjectCombinedSourceCount(test);

            // Rows are not capped: they come from user code, and a cap would not limit the time that code takes.
            case TestExpansionKind.ClassDataSource:
            case TestExpansionKind.TestData:
                return 1;

            case TestExpansionKind.Matrix:
                return ProjectMatrixCount(test, maxTestCasesPerMethod, out matrixCombinations);

            default:
                var argumentSetCount = test.ArgumentSets.IsDefaultOrEmpty ? 1L : test.ArgumentSets.Length;
                return TestCaseExpansionPolicy.ApplyRepeat(argumentSetCount, test.RepeatCount);
        }
    }

    private static long ProjectMatrixCount(
        TestMethodDescriptor test,
        int maxTestCasesPerMethod,
        out ImmutableArray<EquatableArray<ConstantValue>> matrixCombinations)
    {
        matrixCombinations = ImmutableArray<EquatableArray<ConstantValue>>.Empty;

        // ComputeCartesianProduct holds every intermediate product, so the peak is charged and not the final value.
        var combinations = 1L;
        var peak = 1L;

        foreach (var parameter in test.MatrixParameters)
        {
            combinations = TestCaseExpansionPolicy.MultiplyClamped(combinations, parameter.Values.Length);
            peak = Math.Max(peak, combinations);
        }

        if (peak > maxTestCasesPerMethod)
        {
            return peak;
        }

        // The emitter's own expansion gives the exact count. The peak check above keeps it small.
        matrixCombinations = MatrixHelper.ApplyExclusions(
            MatrixHelper.ComputeCartesianProduct(test.MatrixParameters),
            test.MatrixExclusions);

        return TestCaseExpansionPolicy.ApplyRepeat(matrixCombinations.Length, test.RepeatCount);
    }

    private static long ProjectCombinedSourceCount(TestMethodDescriptor test)
    {
        foreach (var source in test.CombinedParameterSources)
        {
            // A source resolved at run time can be empty and make the product zero, so discovery applies the cap instead.
            if (source.Kind != ParameterDataSourceKind.Inline)
            {
                return 1L;
            }
        }

        // The true length is charged, because an empty [Values()] makes the product zero.
        var inlineCombinations = 1L;

        foreach (var source in test.CombinedParameterSources)
        {
            inlineCombinations = TestCaseExpansionPolicy.MultiplyClamped(
                inlineCombinations,
                source.InlineValues.Length);
        }

        return TestCaseExpansionPolicy.ApplyRepeat(inlineCombinations, test.RepeatCount);
    }
}
