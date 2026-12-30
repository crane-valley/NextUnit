using System.Collections;

namespace NextUnit.Internal;

internal static class ClassDataSourceExpander
{
    internal static string BuildRowIdPrefix(ClassDataSourceDescriptor descriptor) =>
        $"{descriptor.BaseId}:ClassData:{string.Join("+", descriptor.DataSourceTypes.Select(type => type.Name))}";

    public static IEnumerable<TestCaseDescriptor> Expand(
        IEnumerable<ClassDataSourceDescriptor> descriptors,
        int? registryMaxTestCasesPerMethod,
        SharedInstanceStore store) =>
        Expand(descriptors, registryMaxTestCasesPerMethod, store, replay: null);

    internal static IEnumerable<TestCaseDescriptor> Expand(
        IEnumerable<ClassDataSourceDescriptor> descriptors,
        int? registryMaxTestCasesPerMethod,
        SharedInstanceStore store,
        ReplayRowSelection? replay)
    {
        var settings = new SourceCaseBudget.Settings();
        foreach (var descriptor in descriptors)
        {
            foreach (var testCase in ExpandSingle(descriptor, registryMaxTestCasesPerMethod, store, settings, replay))
            {
                yield return testCase;
            }
        }
    }

    public static IEnumerable<TestCaseDescriptor> ExpandSingle(
        ClassDataSourceDescriptor descriptor,
        int? registryMaxTestCasesPerMethod = null,
        SharedInstanceStore? store = null) =>
        ExpandSingle(descriptor, registryMaxTestCasesPerMethod, store ?? SharedInstanceStore.Standalone, settings: null);

    private static IEnumerable<TestCaseDescriptor> ExpandSingle(
        ClassDataSourceDescriptor descriptor, int? registryMaxTestCasesPerMethod,
        SharedInstanceStore store, SourceCaseBudget.Settings? settings, ReplayRowSelection? replay = null)
    {
        store.CancellationToken.ThrowIfCancellationRequested();
        // A refused expansion must not run the user's data source classes first.
        TestCaseExpansionLimits.EnsureRepeatWithinLimit(
            descriptor.MethodName,
            descriptor.RepeatCount,
            registryMaxTestCasesPerMethod);

        var budget = (settings ?? new SourceCaseBudget.Settings()).For(descriptor.BaseId, descriptor.RepeatCount);
        var allData = new List<ResolvedTestDataRow>();

        for (var sourceIndex = 0; sourceIndex < descriptor.DataSourceTypes.Length; sourceIndex++)
        {
            store.CancellationToken.ThrowIfCancellationRequested();
            var sourceType = descriptor.DataSourceTypes[sourceIndex];
            var factory = sourceIndex < descriptor.DataSourceFactories.Length
                ? descriptor.DataSourceFactories[sourceIndex]
                : null;
            var reader = sourceIndex < descriptor.DataSourceRowReaders.Length
                ? descriptor.DataSourceRowReaders[sourceIndex]
                : null;
            var instance = store.GetOrCreate(
                sourceType,
                descriptor.SharedType,
                descriptor.SharedKey,
                descriptor.TestClass,
                factory);

            try
            {
                // The store owns the instance. The reader only selects the IEnumerable<T> that NU0009 validated.
                store.CancellationToken.ThrowIfCancellationRequested();
                var rows = reader is not null ? reader(instance) : instance as IEnumerable;

                if (rows is not null)
                {
                    foreach (var item in TestDataExpander.ReadRows(rows, store.CancellationToken, TestDataRowResolver.Resolve, instance, budget))
                    {
                        allData.Add(item);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"Failed to enumerate test data from class '{sourceType.FullName}'",
                    ex);
            }
        }

        var seed = new TestCaseSeed(descriptor);
        var testMethod = seed.ResolveTestInvoker();

        var idPrefix = BuildRowIdPrefix(descriptor);
        var index = 0;
        HashSet<string>? keys = null;
        foreach (var row in allData)
        {
            store.CancellationToken.ThrowIfCancellationRequested();
            var ids = row.GetCaseIds(idPrefix, index, ref keys, descriptor.RepeatCount, seed, replay);
            while (ids.TryTake(store.CancellationToken, out var id, out var repeatIndex))
            {
                yield return seed.CreateTestCase(id, row.Arguments, index, testMethod, row, repeatIndex);
            }

            index++;
        }
    }

}
