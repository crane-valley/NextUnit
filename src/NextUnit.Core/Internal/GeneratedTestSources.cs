using System.ComponentModel;

namespace NextUnit.Internal;

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class GeneratedTestSources
{
    internal GeneratedTestSources()
    {
    }

    internal List<TestDataDescriptor> TestDataList { get; } = [];

    internal List<ClassDataSourceDescriptor> ClassDataList { get; } = [];

    internal List<CombinedDataSourceDescriptor> CombinedList { get; } = [];

    public IReadOnlyList<TestDataDescriptor> TestData => TestDataList;

    public IReadOnlyList<ClassDataSourceDescriptor> ClassData => ClassDataList;

    public IReadOnlyList<CombinedDataSourceDescriptor> Combined => CombinedList;
}
