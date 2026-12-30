using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using NextUnit.Shared;

namespace NextUnit.Internal;

internal static class CombinedDataSourceExpander
{
    internal const string RowSuffixStart = ":Combined[";

    public static IEnumerable<TestCaseDescriptor> Expand(
        IEnumerable<CombinedDataSourceDescriptor> descriptors,
        int? registryMaxTestCasesPerMethod,
        SharedInstanceStore store)
    {
        foreach (var descriptor in descriptors)
        {
            foreach (var testCase in ExpandSingle(descriptor, registryMaxTestCasesPerMethod, store))
            {
                yield return testCase;
            }
        }
    }

    public static IEnumerable<TestCaseDescriptor> ExpandSingle(
        CombinedDataSourceDescriptor descriptor,
        int? registryMaxTestCasesPerMethod,
        SharedInstanceStore? store = null)
    {
        store ??= SharedInstanceStore.Standalone;
        store.CancellationToken.ThrowIfCancellationRequested();
        // GeneratedTestRegistryStore.Current is last-writer-wins, and the VSTest adapter can load several registries.
        TestCaseExpansionLimits.EnsureRepeatIsPositive(descriptor.MethodName, descriptor.RepeatCount);

        var maxTestCasesPerMethod = TestCaseExpansionLimits.ResolveFromEnvironment(registryMaxTestCasesPerMethod);

        var parameterValues = new List<object?[]>();

        // Starting at the repeat factor bounds a lazy source by what its repeats leave of the cap.
        var projected = TestCaseExpansionPolicy.ApplyRepeat(1L, descriptor.RepeatCount);
        var truncated = false;

        foreach (var source in descriptor.ParameterSources)
        {
            // A lazy sequence can exhaust the host while it is drained, before anything checks the product.
            store.CancellationToken.ThrowIfCancellationRequested();
            var perSourceCap = PerSourceCap(projected, maxTestCasesPerMethod);

            try
            {
                var resolved = ResolveParameterValues(source, descriptor.TestClass, perSourceCap, store);
                parameterValues.Add(resolved.Values);

                truncated |= resolved.Truncated;
                projected = TestCaseExpansionPolicy.MultiplyClamped(projected, resolved.Values.Length);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"Failed to resolve values for parameter '{source.ParameterName}' in test '{descriptor.MethodName}'",
                    ex);
            }
        }

        // An empty source makes the product zero, so an oversized sibling must not fail discovery.
        if (projected != 0)
        {
            EnsureWithinExpansionLimit(descriptor, projected, truncated, maxTestCasesPerMethod);
        }

        var combinations = ComputeCartesianProduct(parameterValues);

        var seed = new TestCaseSeed(descriptor);
        var testMethod = seed.ResolveTestInvoker();

        var repeatCount = descriptor.RepeatCount ?? 1;
        var index = 0;
        foreach (var combination in combinations)
        {
            var combinedId = $"{descriptor.BaseId}{RowSuffixStart}{index}]";

            for (var repeatIndex = 0; repeatIndex < repeatCount; repeatIndex++)
            {
                // [Repeat(1)] gets a suffix too, so raising the count never renames the first iteration.
                var suffixedId = descriptor.RepeatCount.HasValue
                    ? $"{combinedId}#{repeatIndex}"
                    : combinedId;

                store.CancellationToken.ThrowIfCancellationRequested();
                yield return seed.CreateTestCase(
                    suffixedId,
                    combination,
                    index,
                    testMethod,
                    repeatIndex: descriptor.RepeatCount.HasValue ? repeatIndex : null);
            }

            index++;
        }
    }

    // A materialized array comes back whole, so its length cannot tell whether the cap cut it off.
    private readonly struct ResolvedSource(object?[] values, bool truncated)
    {
        public object?[] Values { get; } = values;

        public bool Truncated { get; } = truncated;
    }

    private static ResolvedSource ResolveParameterValues(
        ParameterDataSource source,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)] Type testClass,
        int maxValues, SharedInstanceStore store)
    {
        return source.Kind switch
        {
            ParameterDataSourceKind.Inline => new ResolvedSource(source.InlineValues ?? [], truncated: false),
            ParameterDataSourceKind.Member => ResolveMemberValues(source, testClass, maxValues, store),
            ParameterDataSourceKind.Class => ResolveClassValues(source, testClass, maxValues, store),
            _ => new ResolvedSource([], truncated: false)
        };
    }

    private static ResolvedSource ResolveMemberValues(
        ParameterDataSource source,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)] Type testClass,
        int maxValues, SharedInstanceStore store)
    {
        if (source.MemberProvider is not null)
        {
            return EnumerateToArray(source.MemberProvider(), maxValues, store);
        }

        var memberType = source.MemberType ?? testClass;
        var memberName = source.MemberName
            ?? throw new InvalidOperationException("MemberName is required for ValuesFromMember");

        if (DataSourceMemberLookup.TryReadStaticMember(memberType, memberName, out var value))
        {
            return EnumerateToArray(value, maxValues, store);
        }

        throw new InvalidOperationException(
            $"Member '{memberName}' not found on type '{memberType.FullName}'. " +
            "The member must be a static property, field, or parameterless method.");
    }

    private static ResolvedSource ResolveClassValues(ParameterDataSource source, Type testClass, int maxValues, SharedInstanceStore store)
    {
        if (source.ClassDataSourceType is null)
        {
            throw new InvalidOperationException("ClassDataSourceType is required for ValuesFrom");
        }

        var instance = store.GetOrCreate(
            source.ClassDataSourceType,
            source.SharedType,
            source.SharedKey,
            testClass,
            source.ClassDataSourceFactory);

        return EnumerateToArray(instance, maxValues, store, ownedSource: instance);
    }

    private static ResolvedSource EnumerateToArray(
        object? value, int maxValues, SharedInstanceStore store, object? ownedSource = null)
    {
        if (value is null)
        {
            return new ResolvedSource([], truncated: false);
        }

        if (value is object?[] array)
        {
            return new ResolvedSource(array, truncated: false);
        }

        if (value is IEnumerable enumerable)
        {
            // One past the cap tells a cut-off source from one that ends there. PerSourceCap stays below
            // int.MaxValue, because a negative count would make Take yield nothing.
            var drawn = TestDataExpander.ReadRows(enumerable, store.CancellationToken, ownedSource).Take(maxValues + 1).ToArray();

            return drawn.Length > maxValues
                ? new ResolvedSource(drawn[..maxValues], truncated: true)
                : new ResolvedSource(drawn, truncated: false);
        }

        return new ResolvedSource([value], truncated: false);
    }

    // Checks the lengths, because ComputeCartesianProduct holds every combination it builds.
    private static void EnsureWithinExpansionLimit(
        CombinedDataSourceDescriptor descriptor,
        long projected,
        bool truncated,
        int maxTestCasesPerMethod)
    {
        // Only a clamped cap gets here, and expanding a prefix would pass a suite that silently lost cases.
        if (projected <= maxTestCasesPerMethod && !truncated)
        {
            return;
        }

        var countText = truncated || projected == long.MaxValue
            ? $"more than {maxTestCasesPerMethod}"
            : projected.ToString(CultureInfo.InvariantCulture);

        throw new InvalidOperationException(
            $"Test '{descriptor.MethodName}' expands to {countText} test cases, which exceeds the limit of " +
            $"{maxTestCasesPerMethod}. Reduce the parameter data sources, raise the limit for the " +
            $"project with <NextUnitMaxTestCasesPerMethod>, or raise it for this run only with the " +
            $"{TestCaseExpansionLimits.EnvironmentVariableName} environment variable.");
    }

    // One more than the product can afford, so a source that reaches it has already passed the limit.
    private static int PerSourceCap(long projected, int maxTestCasesPerMethod)
    {
        if (projected <= 0 || projected > maxTestCasesPerMethod)
        {
            return 1;
        }

        var affordable = maxTestCasesPerMethod / projected;

        return affordable >= int.MaxValue - 1 ? int.MaxValue - 1 : (int)affordable + 1;
    }

    private static IEnumerable<object?[]> ComputeCartesianProduct(List<object?[]> parameterValues)
    {
        if (parameterValues.Count == 0)
        {
            yield break;
        }

        var indices = new int[parameterValues.Count];
        var lengths = parameterValues.Select(v => v.Length).ToArray();

        if (lengths.Any(l => l == 0))
        {
            yield break;
        }

        while (true)
        {
            var combination = new object?[parameterValues.Count];
            for (var i = 0; i < parameterValues.Count; i++)
            {
                combination[i] = parameterValues[i][indices[i]];
            }
            yield return combination;

            var carry = true;
            for (var i = indices.Length - 1; i >= 0 && carry; i--)
            {
                indices[i]++;
                if (indices[i] >= lengths[i])
                {
                    indices[i] = 0;
                }
                else
                {
                    carry = false;
                }
            }

            if (carry)
            {
                yield break;
            }
        }
    }

}
