namespace NextUnit.Internal;

public sealed class TestMethodMetadata
{
    public int MethodArity { get; init; }

    public string ReturnTypeFullName { get; init; } = "System.Void";

    public IReadOnlyList<string> ParameterTypeFullNames { get; init; } = [];

    public string? FilePath { get; init; }

    public int LineNumber { get; init; }
}
