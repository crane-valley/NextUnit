using NextUnit.Generator.Models;

namespace NextUnit.Generator.Helpers;

internal enum TestExpansionKind
{
    Regular,

    Matrix,

    TestData,

    ClassDataSource,

    CombinedDataSource,
}

internal static class TestExpansionClassifier
{
    public static TestExpansionKind Classify(TestMethodDescriptor test)
    {
        if (!test.CombinedParameterSources.IsDefaultOrEmpty)
        {
            return TestExpansionKind.CombinedDataSource;
        }

        if (!test.ClassDataSources.IsDefaultOrEmpty)
        {
            return TestExpansionKind.ClassDataSource;
        }

        if (!test.TestDataSources.IsDefaultOrEmpty)
        {
            return TestExpansionKind.TestData;
        }

        if (!test.MatrixParameters.IsDefaultOrEmpty)
        {
            return TestExpansionKind.Matrix;
        }

        return TestExpansionKind.Regular;
    }
}
