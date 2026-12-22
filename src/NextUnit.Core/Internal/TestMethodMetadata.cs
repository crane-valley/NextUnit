namespace NextUnit.Internal;

/// <summary>
/// Describes a test declaration without looking up its method at runtime.
/// </summary>
public sealed class TestMethodMetadata
{
    /// <summary>
    /// Gets the number of generic parameters declared by the method.
    /// </summary>
    public int MethodArity { get; init; }

    /// <summary>
    /// Gets the declared return type in metadata format before any asynchronous result is awaited.
    /// </summary>
    public string ReturnTypeFullName { get; init; } = "System.Void";

    /// <summary>
    /// Gets parameter type names in metadata format, including an injected cancellation token.
    /// </summary>
    public IReadOnlyList<string> ParameterTypeFullNames { get; init; } = [];

    /// <summary>
    /// Gets the project-relative file name, or null for sources outside the project.
    /// </summary>
    public string? FilePath { get; init; }

    /// <summary>
    /// Gets the one-based method declaration line, or zero when unavailable.
    /// </summary>
    public int LineNumber { get; init; }
}
