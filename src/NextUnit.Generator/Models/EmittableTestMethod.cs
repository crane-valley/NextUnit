using System.Collections.Immutable;

namespace NextUnit.Generator.Models;

internal readonly struct EmittableTestMethod
{
    private readonly ImmutableArray<EquatableArray<ConstantValue>> _matrixCombinations;

    public EmittableTestMethod(
        TestMethodDescriptor test,
        ImmutableArray<EquatableArray<ConstantValue>> matrixCombinations,
        int projectedCount)
    {
        Test = test;
        _matrixCombinations = matrixCombinations;
        ProjectedCount = projectedCount;
    }

    public TestMethodDescriptor Test { get; }

    public int ProjectedCount { get; }

    // A default ImmutableArray throws on Length and enumeration instead of reading as empty.
    public ImmutableArray<EquatableArray<ConstantValue>> MatrixCombinations =>
        _matrixCombinations.IsDefault
            ? ImmutableArray<EquatableArray<ConstantValue>>.Empty
            : _matrixCombinations;
}
