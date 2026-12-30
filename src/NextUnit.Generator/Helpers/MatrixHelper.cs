using System.Collections.Immutable;
using NextUnit.Generator.Models;

namespace NextUnit.Generator.Helpers;

internal static class MatrixHelper
{
    public static ImmutableArray<EquatableArray<ConstantValue>> ComputeCartesianProduct(
        EquatableArray<MatrixParameterDescriptor> matrixParameters)
    {
        if (matrixParameters.IsDefaultOrEmpty)
        {
            return ImmutableArray<EquatableArray<ConstantValue>>.Empty;
        }

        var combinations = new List<ImmutableArray<ConstantValue>> { ImmutableArray<ConstantValue>.Empty };

        foreach (var parameter in matrixParameters)
        {
            var newCombinations = new List<ImmutableArray<ConstantValue>>();

            foreach (var existingCombination in combinations)
            {
                foreach (var value in parameter.Values)
                {
                    newCombinations.Add(existingCombination.Add(value));
                }
            }

            combinations = newCombinations;
        }

        return combinations
            .Select(static combination => new EquatableArray<ConstantValue>(combination))
            .ToImmutableArray();
    }

    public static ImmutableArray<EquatableArray<ConstantValue>> ApplyExclusions(
        ImmutableArray<EquatableArray<ConstantValue>> combinations,
        EquatableArray<MatrixExclusionDescriptor> exclusions)
    {
        if (exclusions.IsDefaultOrEmpty)
        {
            return combinations;
        }

        return combinations
            .Where(combination => !IsExcluded(combination, exclusions))
            .ToImmutableArray();
    }

    private static bool IsExcluded(
        EquatableArray<ConstantValue> combination,
        EquatableArray<MatrixExclusionDescriptor> exclusions)
    {
        return exclusions.Any(exclusion => MatchesExclusion(combination, exclusion.Values));
    }

    private static bool MatchesExclusion(
        EquatableArray<ConstantValue> combination,
        EquatableArray<ConstantValue> exclusionValues)
    {
        if (combination.Length != exclusionValues.Length)
        {
            return false;
        }

        for (var i = 0; i < combination.Length; i++)
        {
            if (!string.Equals(combination[i].EqualityKey, exclusionValues[i].EqualityKey, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
