namespace NextUnit.Internal;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1032",
    Justification = "The platform needs the affected test to publish a missing prerequisite on its node.")]
internal sealed class MissingDependencyException(
    IReadOnlyList<TestCaseDescriptor> tests,
    IReadOnlyDictionary<TestCaseId, string> errors)
    : InvalidOperationException(string.Join(Environment.NewLine, errors.Values))
{
    public IReadOnlyList<TestCaseDescriptor> Tests { get; } = tests;
    public IReadOnlyDictionary<TestCaseId, string> Errors { get; } = errors;
}

/// <summary>
/// Represents a directed acyclic graph (DAG) of test case dependencies.
/// </summary>
internal sealed class DependencyGraph
{
    /// <summary>
    /// Represents a node in the dependency graph, containing a test case and its relationships.
    /// </summary>
    public sealed class Node
    {
        /// <summary>
        /// Gets the test case descriptor associated with this node.
        /// </summary>
        public TestCaseDescriptor Test { get; }

        /// <summary>
        /// Gets the list of nodes that depend on this test case.
        /// </summary>
        public List<Node> Dependents { get; } = new();

        public ExpandedMethod? Method { get; set; }

        /// <summary>
        /// Gets or sets the number of prerequisite tests that must complete before this test can run.
        /// </summary>
        public int RemainingPrerequisites { get; set; }

        /// <summary>
        /// Initializes a new instance of the <see cref="Node"/> class.
        /// </summary>
        /// <param name="test">The test case descriptor.</param>
        public Node(TestCaseDescriptor test)
        {
            Test = test;
        }
    }

    // Share a single completion point across rows so two expanded methods need O(rows) edges.
    public sealed class ExpandedMethod(TestCaseId id)
    {
        public TestCaseId Id { get; } = id;
        public int RowCount { get; set; }
        public List<Node> Dependents { get; } = [];
    }

    private readonly Dictionary<TestCaseId, Node> _nodes;

    /// <summary>
    /// Initializes a new instance of the <see cref="DependencyGraph"/> class.
    /// </summary>
    /// <param name="nodes">The dictionary of nodes indexed by test case identifier.</param>
    /// <param name="unsuccessfulMethods">Methods with a deferred source already reported as skipped or failed.</param>
    private DependencyGraph(Dictionary<TestCaseId, Node> nodes, IReadOnlySet<TestCaseId>? unsuccessfulMethods)
    {
        _nodes = nodes;
        UnsuccessfulMethods = unsuccessfulMethods;
    }

    public IReadOnlySet<TestCaseId>? UnsuccessfulMethods { get; }

    /// <summary>
    /// Gets the read-only collection of nodes in the dependency graph.
    /// </summary>
    public IReadOnlyDictionary<TestCaseId, Node> Nodes => _nodes;

    /// <summary>
    /// Builds a dependency graph from a collection of test case descriptors.
    /// </summary>
    /// <param name="tests">The test cases to include in the graph.</param>
    /// <param name="unsuccessfulMethods">Methods with a deferred source already reported as skipped or failed.</param>
    /// <returns>A new dependency graph representing the test relationships.</returns>
    /// <exception cref="InvalidOperationException">Thrown when a test depends on a non-existent test.</exception>
    public static DependencyGraph Build(IEnumerable<TestCaseDescriptor> tests, IReadOnlySet<TestCaseId>? unsuccessfulMethods = null)
    {
        var nodes = tests.ToDictionary(t => t.Id, t => new Node(t));
        Dictionary<string, ExpandedMethod>? methods = null;
        Dictionary<TestCaseId, string>? errors = null;

        foreach (var node in nodes.Values)
        {
            foreach (var depId in node.Test.Dependencies)
            {
                // Only a method dependency can refer to multiple rows. A row ID is already exact.
                if (depId.Value.AsSpan().IndexOfAny('[', ':', '#') < 0 &&
                    (methods ??= IndexExpandedMethods(nodes)).TryGetValue(depId.Value, out var method))
                {
                    method.Dependents.Add(node);
                }
                else if (nodes.TryGetValue(depId, out var dependencyNode))
                {
                    dependencyNode.Dependents.Add(node);
                }
                else
                {
                    if (unsuccessfulMethods?.Contains(depId) != true)
                    {
                        errors ??= [];
                        errors.TryAdd(node.Test.Id, $"Missing dependency {depId.Value} for {node.Test.DisplayName}.");
                    }
                    continue;
                }

                node.RemainingPrerequisites++;
            }
        }

        if (errors is not null)
        {
            throw new MissingDependencyException(nodes.Values.Select(node => node.Test).ToArray(), errors);
        }
        return new DependencyGraph(nodes, unsuccessfulMethods);
    }

    private static Dictionary<string, ExpandedMethod> IndexExpandedMethods(Dictionary<TestCaseId, Node> nodes)
    {
        var methods = new Dictionary<string, ExpandedMethod>(StringComparer.Ordinal);
        var lookup = methods.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (var node in nodes.Values)
        {
            // Arguments and matrices use '[', runtime sources use ':', and repeats append '#'.
            var id = node.Test.Id.Value;
            var suffix = id.AsSpan().IndexOfAny('[', ':', '#');
            if (suffix <= 0)
            {
                continue;
            }

            if (!lookup.TryGetValue(id.AsSpan(0, suffix), out var method))
            {
                var methodId = new TestCaseId(id[..suffix]);
                method = new ExpandedMethod(methodId);
                methods.Add(methodId.Value, method);
                // A name-only dependency also covers a parameterless overload in the selection.
                if (nodes.TryGetValue(methodId, out var plain))
                {
                    plain.Method = method;
                    method.RowCount++;
                }
            }
            node.Method = method;
            method.RowCount++;
        }

        return methods;
    }
}
