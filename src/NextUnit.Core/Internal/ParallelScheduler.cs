using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace NextUnit.Internal;

/// <summary>
/// Schedules and coordinates the parallel execution of test cases based on dependencies and parallel execution constraints.
/// </summary>
internal sealed class ParallelScheduler
{
    private const int Completed = -1;
    private readonly DependencyGraph _graph;
    private readonly int _globalMaxDegreeOfParallelism;
    private readonly ConcurrentDictionary<TestCaseId, TestOutcome> _outcomes = new();

    // The engine owns the expanded selection for the lifetime of this run. A uniform
    // independent batch can therefore share that list without another copy.
    public static (IAsyncEnumerable<TestBatch> Batches, ParallelScheduler? Tracker) Plan(
        List<TestCaseDescriptor> selection,
        IReadOnlySet<TestCaseId>? unsuccessfulMethods,
        CancellationToken token)
    {
        if (unsuccessfulMethods is { Count: > 0 }
            || selection.Exists(static t => t.Dependencies.Count != 0 || t.DependencyInfos.Count != 0))
        {
            var tracker = new ParallelScheduler(DependencyGraph.Build(selection, unsuccessfulMethods));
            return (tracker.GetExecutionBatchesAsync(token), tracker);
        }

        // Match DependencyGraph.Build's duplicate and null ID diagnostics before setup,
        // including when a hand-written registry is invalid and the run was cancelled.
        var ids = new Dictionary<TestCaseId, byte>(selection.Count);
        foreach (var test in selection)
        {
            ids.Add(test.Id, 0);
        }
        return (IndependentAsync(selection, token), null);
    }

    private static async IAsyncEnumerable<TestBatch> IndependentAsync(
        List<TestCaseDescriptor> selection, [EnumeratorCancellation] CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        foreach (var batch in GroupIntoBatches(selection, Environment.ProcessorCount, token))
        {
            token.ThrowIfCancellationRequested();
            yield return batch;
        }
    }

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
            _graph.Nodes.Values.Where(static n => n.RemainingPrerequisites == 0));

        // remainingDeps already records completed rows. Only method-wide dependencies
        // and failed deferred sources need a completion marker outside that table.
        var completedMethods = _graph.UnsuccessfulMethods?.ToHashSet() ?? [];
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
            remainingDeps[node.Test.Id] = Completed;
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
                completedMethods.Add(method.Id);
                ReleaseDependents(method.Dependents);
            }
        }

        while (ready.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (ready.Count == 1)
            {
                var single = ready.Dequeue();
                if (!AreDependenciesComplete(single, remainingDeps, completedMethods))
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
            var readyTests = new List<TestCaseDescriptor>(ready.Count);
            var testsToSkip = new List<DependencyGraph.Node>();
            while (ready.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var node = ready.Dequeue();
                if (!AreDependenciesComplete(node, remainingDeps, completedMethods))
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
                    readyTests.Add(node.Test);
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
            var batches = GroupIntoBatches(readyTests, _globalMaxDegreeOfParallelism, cancellationToken);

            foreach (var batch in batches)
            {
                cancellationToken.ThrowIfCancellationRequested();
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
                Tests = _graph.Nodes.Values.Where(n => remainingDeps[n.Test.Id] != Completed).Select(n => n.Test).ToArray(),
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

    private static List<TestBatch> GroupIntoBatches(
        List<TestCaseDescriptor> ready, int maxDegree, CancellationToken token)
    {
        if (ready.Count == 0)
        {
            return [];
        }

        if (IsUniform(ready, token))
        {
            return [Batch(ready, ready[0].Parallel.ParallelLimit ?? maxDegree)];
        }

        return GroupByConstraints(ready, maxDegree, token);
    }

    // Keep grouping and sorting out of the JIT path for a uniform selection.
    private static List<TestBatch> GroupByConstraints(
        List<TestCaseDescriptor> ready, int maxDegree, CancellationToken token)
    {
        // A serial constraint takes precedence even when a test inherits a group.
        static bool InGroup(TestCaseDescriptor test) =>
            !test.Parallel.NotInParallel && test.Parallel.ParallelGroup is not null;

        var result = new List<TestBatch>();
        foreach (var group in ready.Where(InGroup).GroupBy(static t => t.Parallel.ParallelGroup!))
        {
            token.ThrowIfCancellationRequested();
            var ordered = group.OrderByDescending(static t => t.Priority).ToList();
            result.Add(Batch(ordered, ordered.Min(static t => t.Parallel.ParallelLimit) ?? maxDegree, group: group.Key));
        }

        var serial = new List<TestCaseDescriptor>();
        var keyed = new List<TestCaseDescriptor>();
        var parallel = new List<TestCaseDescriptor>();
        foreach (var test in ready.Where(static t => !InGroup(t)).OrderByDescending(static t => t.Priority))
        {
            token.ThrowIfCancellationRequested();
            if (!test.Parallel.NotInParallel)
            {
                parallel.Add(test);
            }
            else if (test.Parallel.ConstraintKeys.Count == 0)
            {
                serial.Add(test);
            }
            else
            {
                keyed.Add(test);
            }
        }

        if (serial.Count > 0)
        {
            result.Add(Batch(serial, 1, serial: true));
        }
        if (keyed.Count > 0)
        {
            AddSerialGroups(keyed, result, token);
        }
        foreach (var group in parallel.GroupBy(t => t.Parallel.ParallelLimit ?? maxDegree))
        {
            token.ThrowIfCancellationRequested();
            result.Add(Batch(group.ToList(), group.Key));
        }
        return result;
    }

    private static bool IsUniform(List<TestCaseDescriptor> ready, CancellationToken token)
    {
        var first = ready[0];
        foreach (var test in ready)
        {
            token.ThrowIfCancellationRequested();
            if (test.Priority != first.Priority || test.Parallel.NotInParallel ||
                test.Parallel.ParallelGroup is not null || test.Parallel.ParallelLimit != first.Parallel.ParallelLimit)
            {
                return false;
            }
        }
        return true;
    }

    private static TestBatch Batch(List<TestCaseDescriptor> tests, int limit,
        bool serial = false, string? group = null, IReadOnlyList<string>? keys = null) => new()
        {
            Tests = tests,
            MaxDegreeOfParallelism = limit,
            IsSerial = serial,
            ParallelGroup = group,
            ConstraintKeys = keys ?? []
        };

    private static void AddSerialGroups(List<TestCaseDescriptor> tests, List<TestBatch> result, CancellationToken token)
    {
        // A negative root stores the component size. Non-roots point to a parent.
        var parents = new int[tests.Count];
        Array.Fill(parents, -1);
        int Find(int index)
        {
            while (parents[index] >= 0)
            {
                var next = parents[index];
                if (parents[next] >= 0)
                {
                    parents[index] = parents[next];
                }
                index = next;
            }
            return index;
        }

        var owner = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < tests.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var key in tests[i].Parallel.ConstraintKeys)
            {
                token.ThrowIfCancellationRequested();
                if (!owner.TryGetValue(key, out var previous))
                {
                    owner.Add(key, i);
                    continue;
                }
                var a = Find(previous);
                var b = Find(i);
                if (a == b)
                {
                    continue;
                }
                if (parents[a] > parents[b])
                {
                    (a, b) = (b, a);
                }
                parents[a] += parents[b];
                parents[b] = a;
            }
        }

        // Component order is the first occurrence in priority order, independent of the chosen root.
        var groups = new Dictionary<int, (List<TestCaseDescriptor> Cases, List<string> Keys)>();
        for (var i = 0; i < tests.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var root = Find(i);
            if (!groups.TryGetValue(root, out var group))
            {
                group = (new List<TestCaseDescriptor>(-parents[root]), []);
                groups.Add(root, group);
                result.Add(Batch(group.Cases, 1, serial: true, keys: group.Keys));
            }
            group.Cases.Add(tests[i]);
            foreach (var key in tests[i].Parallel.ConstraintKeys)
            {
                token.ThrowIfCancellationRequested();
                if (owner.Remove(key))
                {
                    group.Keys.Add(key);
                }
            }
        }
    }

    private static bool AreDependenciesComplete(
        DependencyGraph.Node node,
        Dictionary<TestCaseId, int> remainingDeps,
        HashSet<TestCaseId> completedMethods)
    {
        foreach (var depInfo in node.Test.DependencyInfos)
        {
            var id = depInfo.DependsOnId;
            if (remainingDeps.GetValueOrDefault(id) != Completed && !completedMethods.Contains(id))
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
