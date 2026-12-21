using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace NextUnit.Internal;

/// <summary>
/// Schedules and coordinates the parallel execution of test cases based on dependencies and parallel execution constraints.
/// </summary>
internal sealed class ParallelScheduler
{
    private readonly DependencyGraph _graph;
    private readonly int _globalMaxDegreeOfParallelism;
    private readonly ConcurrentDictionary<TestCaseId, TestOutcome> _outcomes = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="ParallelScheduler"/> class.
    /// </summary>
    /// <param name="graph">The dependency graph containing test cases and their relationships.</param>
    /// <param name="maxDegreeOfParallelism">The maximum number of tests that can run in parallel globally. Defaults to processor count.</param>
    public ParallelScheduler(DependencyGraph graph, int? maxDegreeOfParallelism = null)
    {
        _graph = graph;
        _globalMaxDegreeOfParallelism = maxDegreeOfParallelism ?? Environment.ProcessorCount;
    }

    /// <summary>
    /// Reports the outcome of a test execution. Used to determine whether dependent tests should be skipped.
    /// </summary>
    /// <param name="testId">The test case identifier.</param>
    /// <param name="outcome">The test outcome.</param>
    public void ReportOutcome(TestCaseId testId, TestOutcome outcome)
    {
        if (_graph.Nodes.TryGetValue(testId, out var node) &&
            (node.Dependents.Count > 0 || node.Method is { Dependents.Count: > 0 }))
        {
            _outcomes.TryAdd(testId, outcome);
        }
    }

    /// <summary>
    /// Gets an asynchronous stream of test batches ready for parallel execution.
    /// Each batch contains tests that can be executed in parallel.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>An asynchronous enumerable of test batch descriptors.</returns>
    public async IAsyncEnumerable<TestBatch> GetExecutionBatchesAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var remainingDeps = _graph.Nodes.Values.ToDictionary(
            n => n.Test.Id,
            n => n.RemainingPrerequisites);

        var ready = new Queue<DependencyGraph.Node>(
            _graph.Nodes.Values.Where(n => remainingDeps[n.Test.Id] == 0));

        var completed = _graph.UnsuccessfulMethods?.ToHashSet() ?? [];
        var finishedRows = new Dictionary<TestCaseId, int>();
        var processed = 0;

        void ReleaseDependents(List<DependencyGraph.Node> dependents)
        {
            foreach (var dependent in dependents)
            {
                if (--remainingDeps[dependent.Test.Id] == 0)
                {
                    ready.Enqueue(dependent);
                }
            }
        }

        void Complete(DependencyGraph.Node node)
        {
            processed++;
            remainingDeps[node.Test.Id] = -1;
            completed.Add(node.Test.Id);
            ReleaseDependents(node.Dependents);
            if (node.Method is not { Dependents.Count: > 0 } method)
            {
                return;
            }

            if (_outcomes.TryGetValue(node.Test.Id, out var outcome) && outcome != TestOutcome.Passed)
            {
                // A passing parameterless overload may already have recorded this ID.
                _outcomes[method.Id] = outcome;
            }

            var count = finishedRows.GetValueOrDefault(method.Id) + 1;
            finishedRows[method.Id] = count;
            if (count == method.RowCount)
            {
                completed.Add(method.Id);
                ReleaseDependents(method.Dependents);
            }
        }

        while (ready.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (ready.Count == 1)
            {
                var single = ready.Dequeue();
                if (!AreDependenciesComplete(single, completed))
                {
                    continue;
                }

                var skip = ShouldSkipDueToFailedDependencies(single);
                if (skip)
                {
                    ReportOutcome(single.Test.Id, TestOutcome.Skipped);
                    Complete(single);
                }
                yield return SingleBatch(single.Test, skip);
                if (!skip)
                {
                    Complete(single);
                }
                continue;
            }

            // Collect all tests that are ready to run, separating those to skip
            var readyTests = new List<DependencyGraph.Node>();
            var testsToSkip = new List<DependencyGraph.Node>();
            while (ready.Count > 0)
            {
                var node = ready.Dequeue();
                if (!AreDependenciesComplete(node, completed))
                {
                    // Dependencies not complete yet, can't run - shouldn't happen as we check remainingDeps
                    continue;
                }
                if (ShouldSkipDueToFailedDependencies(node))
                {
                    testsToSkip.Add(node);
                }
                else
                {
                    readyTests.Add(node);
                }
            }

            // Handle tests that should be skipped due to failed dependencies
            // Mark them as completed and decrement dependents so they can be evaluated
            foreach (var node in testsToSkip)
            {
                // Report as skipped and mark completed
                ReportOutcome(node.Test.Id, TestOutcome.Skipped);
                Complete(node);
            }

            // Yield skip batch if any tests need to be reported as skipped
            if (testsToSkip.Count > 0)
            {
                yield return new TestBatch
                {
                    Tests = testsToSkip.Select(n => n.Test.WithSkipReason("Dependency failed")).ToList(),
                    MaxDegreeOfParallelism = 1,
                    IsSerial = true,
                    IsSkipBatch = true,
                    ParallelGroup = null,
                    ConstraintKeys = Array.Empty<string>()
                };
            }

            if (readyTests.Count == 0)
            {
                continue;
            }

            // Group tests into batches based on parallel constraints
            var batches = GroupIntoBatches(readyTests);

            foreach (var batch in batches)
            {
                yield return batch;

                // Mark all tests in this batch as completed
                foreach (var test in batch.Tests)
                {
                    Complete(_graph.Nodes[test.Id]);
                }
            }
        }

        // A hand-built registry can bypass the generator's cycle check. Never let the
        // runnable subset stand in for the entire selection when the queue stalls.
        if (processed != _graph.Nodes.Count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return new TestBatch
            {
                Tests = _graph.Nodes.Values.Where(n => remainingDeps[n.Test.Id] >= 0).Select(n => n.Test).ToArray(),
                HasUnresolvedDependencies = true,
                MaxDegreeOfParallelism = 1,
                IsSerial = true,
                ParallelGroup = null,
                ConstraintKeys = []
            };
        }
    }

    private TestBatch SingleBatch(TestCaseDescriptor test, bool skip)
    {
        var parallel = test.Parallel;
        var serial = skip || parallel.NotInParallel;
        return new TestBatch
        {
            Tests = [skip ? test.WithSkipReason("Dependency failed") : test],
            MaxDegreeOfParallelism = serial ? 1 : parallel.ParallelLimit ?? _globalMaxDegreeOfParallelism,
            IsSerial = serial,
            IsSkipBatch = skip,
            ParallelGroup = serial ? null : parallel.ParallelGroup,
            ConstraintKeys = !skip && parallel.NotInParallel ? parallel.ConstraintKeys.Distinct().ToArray() : []
        };
    }

    /// <summary>
    /// Groups ready tests into batches based on parallel execution constraints.
    /// </summary>
    /// <param name="readyTests">The list of tests ready for execution.</param>
    /// <returns>A list of test batches.</returns>
    private List<TestBatch> GroupIntoBatches(List<DependencyGraph.Node> readyTests)
    {
        var batches = new List<TestBatch>();

        // Serial batches run exclusively, including tests that also inherit a parallel group.
        var groupedTests = readyTests
            .Where(n => n.Test.Parallel.ParallelGroup is not null && !n.Test.Parallel.NotInParallel)
            .GroupBy(n => n.Test.Parallel.ParallelGroup!)
            .Select(g => (Group: g.Key, Nodes: g.OrderByDescending(n => n.Test.Priority).ToList()))
            .ToList();

        // Sort ungrouped tests by priority (descending - higher priority first)
        var ungroupedTests = readyTests
            .Where(n => n.Test.Parallel.ParallelGroup is null || n.Test.Parallel.NotInParallel)
            .OrderByDescending(n => n.Test.Priority)
            .ToList();

        // Create batches for each parallel group (group runs exclusively)
        foreach (var (groupKey, nodes) in groupedTests)
        {
            var groupTests = nodes.Select(n => n.Test).ToList();
            var limit = groupTests.Min(t => t.Parallel.ParallelLimit) ?? _globalMaxDegreeOfParallelism;

            batches.Add(new TestBatch
            {
                Tests = groupTests,
                MaxDegreeOfParallelism = limit,
                IsSerial = false,
                ParallelGroup = groupKey,
                ConstraintKeys = Array.Empty<string>()
            });
        }

        // Handle ungrouped tests
        // Separate by constraint keys and NotInParallel flag
        var serialWithoutKeys = ungroupedTests
            .Where(n => n.Test.Parallel.NotInParallel && n.Test.Parallel.ConstraintKeys.Count == 0)
            .ToList();

        var serialWithKeys = ungroupedTests
            .Where(n => n.Test.Parallel.NotInParallel && n.Test.Parallel.ConstraintKeys.Count > 0)
            .ToList();

        var parallelTests = ungroupedTests
            .Where(n => !n.Test.Parallel.NotInParallel)
            .ToList();

        // Tests without constraint keys share the same global serial constraint.
        if (serialWithoutKeys.Count > 0)
        {
            batches.Add(new TestBatch
            {
                Tests = serialWithoutKeys.Select(static node => node.Test).ToList(),
                MaxDegreeOfParallelism = 1,
                IsSerial = true,
                ParallelGroup = null,
                ConstraintKeys = Array.Empty<string>()
            });
        }

        // Group tests with constraint keys by their keys
        // Tests sharing any constraint key cannot run in parallel
        var constraintKeyGroups = GroupByConstraintKeys(serialWithKeys);
        foreach (var constraintGroup in constraintKeyGroups)
        {
            batches.Add(new TestBatch
            {
                Tests = constraintGroup.Nodes.Select(static node => node.Test).ToList(),
                MaxDegreeOfParallelism = 1,
                IsSerial = true,
                ParallelGroup = null,
                ConstraintKeys = constraintGroup.Keys.ToArray()
            });
        }

        // Group parallel tests by their ParallelLimit, preserving priority order within each group
        var testsByLimit = parallelTests.GroupBy(n => n.Test.Parallel.ParallelLimit ?? _globalMaxDegreeOfParallelism);
        foreach (var group in testsByLimit)
        {
            batches.Add(new TestBatch
            {
                Tests = group.Select(static node => node.Test).ToList(),
                MaxDegreeOfParallelism = group.Key,
                IsSerial = false,
                ParallelGroup = null,
                ConstraintKeys = Array.Empty<string>()
            });
        }

        return batches;
    }

    /// <summary>
    /// Groups tests by constraint keys using union-find to merge tests sharing any key.
    /// </summary>
    private static List<ConstraintKeyGroup> GroupByConstraintKeys(List<DependencyGraph.Node> tests)
    {
        if (tests.Count == 0)
        {
            return new List<ConstraintKeyGroup>();
        }

        // Build a mapping of constraint key to test indices
        var keyToIndices = new Dictionary<string, List<int>>();
        for (var i = 0; i < tests.Count; i++)
        {
            foreach (var key in tests[i].Test.Parallel.ConstraintKeys)
            {
                if (!keyToIndices.TryGetValue(key, out var indices))
                {
                    indices = new List<int>();
                    keyToIndices[key] = indices;
                }
                indices.Add(i);
            }
        }

        // Union-find to group tests sharing any constraint key
        var parent = new int[tests.Count];
        for (var i = 0; i < parent.Length; i++)
        {
            parent[i] = i;
        }

        int Find(int x)
        {
            if (parent[x] != x)
            {
                parent[x] = Find(parent[x]);
            }
            return parent[x];
        }

        void Union(int x, int y)
        {
            var px = Find(x);
            var py = Find(y);
            if (px != py)
            {
                parent[px] = py;
            }
        }

        // Union tests that share any constraint key
        foreach (var indices in keyToIndices.Values)
        {
            for (var i = 1; i < indices.Count; i++)
            {
                Union(indices[0], indices[i]);
            }
        }

        // Group tests by their root parent
        var groups = new Dictionary<int, (HashSet<string> Keys, List<DependencyGraph.Node> Nodes)>();
        for (var i = 0; i < tests.Count; i++)
        {
            var root = Find(i);
            if (!groups.TryGetValue(root, out var group))
            {
                group = (new HashSet<string>(), new List<DependencyGraph.Node>());
                groups[root] = group;
            }
            group.Nodes.Add(tests[i]);
            foreach (var key in tests[i].Test.Parallel.ConstraintKeys)
            {
                group.Keys.Add(key);
            }
        }

        return groups.Values.Select(g => new ConstraintKeyGroup(g.Keys, g.Nodes)).ToList();
    }

    /// <summary>
    /// Checks whether all dependencies of a test have completed.
    /// </summary>
    /// <param name="node">The test node to check.</param>
    /// <param name="completed">The set of completed test identifiers.</param>
    /// <returns><c>true</c> if all dependencies have completed; otherwise, <c>false</c>.</returns>
    private static bool AreDependenciesComplete(DependencyGraph.Node node, HashSet<TestCaseId> completed)
    {
        foreach (var depInfo in node.Test.DependencyInfos)
        {
            if (!completed.Contains(depInfo.DependsOnId))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Determines whether a test should be skipped because a dependency failed or was skipped.
    /// </summary>
    /// <param name="node">The test node to check.</param>
    /// <returns><c>true</c> if the test should be skipped due to failed dependencies; otherwise, <c>false</c>.</returns>
    private bool ShouldSkipDueToFailedDependencies(DependencyGraph.Node node)
    {
        foreach (var depInfo in node.Test.DependencyInfos)
        {
            if (!depInfo.ProceedOnFailure &&
                (_graph.UnsuccessfulMethods?.Contains(depInfo.DependsOnId) == true ||
                    (_outcomes.TryGetValue(depInfo.DependsOnId, out var outcome) && outcome != TestOutcome.Passed)))
            {
                return true;
            }
        }
        return false;
    }

    private sealed class ConstraintKeyGroup
    {
        public ConstraintKeyGroup(HashSet<string> keys, List<DependencyGraph.Node> nodes)
        {
            Keys = keys;
            Nodes = nodes;
        }

        public HashSet<string> Keys { get; }
        public List<DependencyGraph.Node> Nodes { get; }
    }
}

/// <summary>
/// Represents a batch of tests that can be executed in parallel.
/// </summary>
internal sealed class TestBatch
{
    /// <summary>
    /// Gets or initializes the tests in this batch.
    /// </summary>
    public required IReadOnlyList<TestCaseDescriptor> Tests { get; init; }

    /// <summary>
    /// Gets or initializes the maximum degree of parallelism for this batch.
    /// </summary>
    public required int MaxDegreeOfParallelism { get; init; }

    /// <summary>
    /// Gets or initializes a value indicating whether this batch must be executed serially.
    /// </summary>
    public required bool IsSerial { get; init; }

    /// <summary>
    /// Gets or initializes a value indicating whether this batch contains tests that should be
    /// reported as skipped due to failed dependencies.
    /// </summary>
    public bool IsSkipBatch { get; init; }

    public bool HasUnresolvedDependencies { get; init; }

    /// <summary>
    /// Gets or initializes the parallel group name for this batch, if any.
    /// </summary>
    public required string? ParallelGroup { get; init; }

    /// <summary>
    /// Gets or initializes the constraint keys that apply to this batch.
    /// </summary>
    public required IReadOnlyList<string> ConstraintKeys { get; init; }
}
