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

internal sealed class DependencyGraph
{
    public sealed class Node
    {
        public TestCaseDescriptor Test { get; }

        public List<Node> Dependents { get; } = new();

        public ExpandedMethod? Method { get; set; }

        public int RemainingPrerequisites { get; set; }

        public Node(TestCaseDescriptor test)
        {
            Test = test;
        }
    }

    public sealed class ExpandedMethod(TestCaseId id)
    {
        public TestCaseId Id { get; } = id;
        public int RowCount { get; set; }
        public List<Node> Dependents { get; } = [];
    }

    private readonly Dictionary<TestCaseId, Node> _nodes;

    private DependencyGraph(Dictionary<TestCaseId, Node> nodes, IReadOnlySet<TestCaseId>? unsuccessfulMethods)
    {
        _nodes = nodes;
        UnsuccessfulMethods = unsuccessfulMethods;
    }

    public IReadOnlySet<TestCaseId>? UnsuccessfulMethods { get; }

    public IReadOnlyDictionary<TestCaseId, Node> Nodes => _nodes;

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
                if (FindRowSuffix(depId.Value) < 0 &&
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

    public static TestCaseId GetMethodId(TestCaseId id) =>
        FindRowSuffix(id.Value) is > 0 and var suffix ? new TestCaseId(id.Value[..suffix]) : id;

    private static int FindRowSuffix(string id) => id.AsSpan().IndexOfAny('[', ':', '#');

    private static Dictionary<string, ExpandedMethod> IndexExpandedMethods(Dictionary<TestCaseId, Node> nodes)
    {
        var methods = new Dictionary<string, ExpandedMethod>(StringComparer.Ordinal);
        var lookup = methods.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (var node in nodes.Values)
        {
            var id = node.Test.Id.Value;
            var suffix = FindRowSuffix(id);
            if (suffix <= 0)
            {
                continue;
            }

            if (!lookup.TryGetValue(id.AsSpan(0, suffix), out var method))
            {
                var methodId = new TestCaseId(id[..suffix]);
                method = new ExpandedMethod(methodId);
                methods.Add(methodId.Value, method);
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
