using System.Collections;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace NextUnit;

public static partial class Assert
{
    /// <summary>
    /// Verifies that a collection contains a specific element.
    /// </summary>
    /// <typeparam name="T">The type of elements in the collection.</typeparam>
    /// <param name="expected">The element expected to be in the collection.</param>
    /// <param name="collection">The collection to search.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the collection does not contain the expected element.</exception>
    public static void Contains<T>(T expected, IEnumerable<T> collection, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(collection);

        if (!collection.Contains(expected))
        {
            throw new AssertionFailedException(
                message ?? $"Collection does not contain expected element: {DescribeValue(expected)}");
        }
    }

    /// <summary>
    /// Verifies that a collection contains a specific element using a custom comparer.
    /// </summary>
    /// <typeparam name="T">The type of elements in the collection.</typeparam>
    /// <param name="expected">The element expected to be in the collection.</param>
    /// <param name="collection">The collection to search.</param>
    /// <param name="comparer">The comparer for the elements.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the collection does not contain the expected element.</exception>
    [OverloadResolutionPriority(-1)]
    public static void Contains<T>(T expected, IEnumerable<T> collection, IEqualityComparer<T> comparer, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(comparer);

        if (!collection.Contains(expected, comparer))
        {
            throw new AssertionFailedException(
                message ?? $"Collection does not contain expected element: {DescribeValue(expected)}");
        }
    }

    /// <summary>
    /// Verifies that a dictionary contains a key and returns its value.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="expected">The key expected to be in the dictionary.</param>
    /// <param name="dictionary">The dictionary to search.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <returns>The value for the key.</returns>
    /// <exception cref="AssertionFailedException">Thrown when the dictionary does not contain the key.</exception>
    public static TValue Contains<TKey, TValue>(
        TKey expected, IReadOnlyDictionary<TKey, TValue> dictionary, string? message = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);

        return dictionary.TryGetValue(expected, out var value)
            ? value
            : throw new AssertionFailedException(
                message ?? $"Dictionary does not contain expected key: {DescribeValue(expected)}");
    }

    /// <summary>
    /// Verifies that a collection contains an element matching a predicate.
    /// </summary>
    /// <typeparam name="T">The type of elements in the collection.</typeparam>
    /// <param name="collection">The collection to search.</param>
    /// <param name="filter">The predicate to match elements against.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <returns>The first element matching the predicate.</returns>
    /// <exception cref="AssertionFailedException">Thrown when the collection does not contain an element matching the predicate.</exception>
    public static T Contains<T>(IEnumerable<T> collection, Predicate<T> filter, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(filter);

        foreach (var item in collection)
        {
            if (filter(item))
            {
                return item;
            }
        }

        throw new AssertionFailedException(
            message ?? "Collection does not contain an element matching the predicate.");
    }

    /// <summary>
    /// Verifies that a collection does not contain a specific element.
    /// </summary>
    /// <typeparam name="T">The type of elements in the collection.</typeparam>
    /// <param name="notExpected">The element that should not be in the collection.</param>
    /// <param name="collection">The collection to search.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the collection contains the element.</exception>
    public static void DoesNotContain<T>(T notExpected, IEnumerable<T> collection, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(collection);

        if (collection.Contains(notExpected))
        {
            throw new AssertionFailedException(
                message ?? $"Collection should not contain element: {DescribeValue(notExpected)}");
        }
    }

    /// <summary>
    /// Verifies that a collection does not contain a specific element using a custom comparer.
    /// </summary>
    /// <typeparam name="T">The type of elements in the collection.</typeparam>
    /// <param name="notExpected">The element that should not be in the collection.</param>
    /// <param name="collection">The collection to search.</param>
    /// <param name="comparer">The comparer for the elements.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the collection contains the element.</exception>
    [OverloadResolutionPriority(-1)]
    public static void DoesNotContain<T>(
        T notExpected, IEnumerable<T> collection, IEqualityComparer<T> comparer, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(comparer);

        if (collection.Contains(notExpected, comparer))
        {
            throw new AssertionFailedException(
                message ?? $"Collection should not contain element: {DescribeValue(notExpected)}");
        }
    }

    /// <summary>
    /// Verifies that a dictionary does not contain a key.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="notExpected">The key that should not be in the dictionary.</param>
    /// <param name="dictionary">The dictionary to search.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the dictionary contains the key.</exception>
    public static void DoesNotContain<TKey, TValue>(
        TKey notExpected, IReadOnlyDictionary<TKey, TValue> dictionary, string? message = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);

        if (dictionary.ContainsKey(notExpected))
        {
            throw new AssertionFailedException(
                message ?? $"Dictionary should not contain key: {DescribeValue(notExpected)}");
        }
    }

    /// <summary>
    /// Verifies that no element occurs twice in a collection.
    /// </summary>
    /// <typeparam name="T">The type of elements in the collection.</typeparam>
    /// <param name="collection">The collection to verify.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when an element occurs more than once.</exception>
    public static void Distinct<T>(IEnumerable<T> collection, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(collection);

        var seen = new HashSet<T>();
        foreach (var item in collection)
        {
            if (!seen.Add(item))
            {
                throw new AssertionFailedException(
                    message ?? $"Collection contains a duplicate element: {DescribeValue(item)}");
            }
        }
    }

    /// <summary>
    /// Verifies that a collection does not contain an element matching a predicate.
    /// </summary>
    /// <typeparam name="T">The type of elements in the collection.</typeparam>
    /// <param name="collection">The collection to search.</param>
    /// <param name="filter">The predicate to match elements against.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the collection contains an element matching the predicate.</exception>
    public static void DoesNotContain<T>(IEnumerable<T> collection, Predicate<T> filter, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(filter);

        foreach (var item in collection)
        {
            if (filter(item))
            {
                throw new AssertionFailedException(
                    message ?? "Collection should not contain an element matching the predicate.");
            }
        }
    }

    /// <summary>
    /// Verifies that all elements in a collection satisfy a condition.
    /// </summary>
    /// <typeparam name="T">The type of elements in the collection.</typeparam>
    /// <param name="collection">The collection to verify.</param>
    /// <param name="action">The action to perform on each element.</param>
    /// <exception cref="AssertionFailedException">Thrown when any element fails the condition.</exception>
    public static void All<T>(IEnumerable<T> collection, Action<T> action)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(action);

        var index = 0;
        foreach (var item in collection)
        {
            try
            {
                action(item);
            }
            catch (AssertionFailedException ex)
            {
                throw new AssertionFailedException(
                    $"Assert.All failed at index {index}: {ex.Message}",
                    ex);
            }
            index++;
        }
    }

    /// <summary>
    /// Verifies that all elements in a collection satisfy an asynchronous condition. Elements are checked one at a time.
    /// </summary>
    /// <typeparam name="T">The type of elements in the collection.</typeparam>
    /// <param name="collection">The collection to verify.</param>
    /// <param name="action">The asynchronous action to perform on each element.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="action"/> returns a null task.</exception>
    /// <exception cref="AssertionFailedException">Thrown when any element fails the condition.</exception>
    public static async Task AllAsync<T>(IEnumerable<T> collection, Func<T, Task> action)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(action);

        var index = 0;
        foreach (var item in collection)
        {
            try
            {
                var task = action(item) ?? throw new ArgumentException(NullTaskMessage, nameof(action));
                await task.ConfigureAwait(false);
            }
            catch (AssertionFailedException ex)
            {
                throw new AssertionFailedException($"Assert.AllAsync failed at index {index}: {ex.Message}", ex);
            }
            index++;
        }
    }

    /// <summary>
    /// Verifies that a collection has one element for each inspector and that each element passes its inspector.
    /// </summary>
    /// <typeparam name="T">The type of elements in the collection.</typeparam>
    /// <param name="collection">The collection to verify.</param>
    /// <param name="elementInspectors">The checks, in the order of the elements.</param>
    /// <exception cref="AssertionFailedException">Thrown when the count differs or an element fails its check.</exception>
    public static void Collection<T>(IEnumerable<T> collection, params Action<T>[] elementInspectors)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(elementInspectors);

        var items = collection.ToArray();
        if (items.Length != elementInspectors.Length)
        {
            throw new AssertionFailedException(
                $"Collections have different counts. Expected: {elementInspectors.Length}; Actual: {items.Length}");
        }

        for (var index = 0; index < items.Length; index++)
        {
            try
            {
                elementInspectors[index](items[index]);
            }
            catch (AssertionFailedException ex)
            {
                throw new AssertionFailedException($"Assert.Collection failed at index {index}: {ex.Message}", ex);
            }
        }
    }

    /// <summary>
    /// Verifies that a collection contains exactly one element.
    /// </summary>
    /// <typeparam name="T">The type of elements in the collection.</typeparam>
    /// <param name="collection">The collection to verify.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <returns>The single element in the collection.</returns>
    /// <exception cref="AssertionFailedException">Thrown when the collection does not contain exactly one element.</exception>
    public static T Single<T>(IEnumerable<T> collection, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(collection);

        if (collection is IList<T> list)
        {
            return list.Count switch
            {
                1 => list[0],
                0 => throw new AssertionFailedException(message ?? "Collection is empty. Expected exactly one element."),
                var size => throw new AssertionFailedException(
                    message ?? $"Collection contains {size} elements. Expected exactly one element.")
            };
        }

        using var enumerator = collection.GetEnumerator();
        if (!enumerator.MoveNext())
        {
            throw new AssertionFailedException(
                message ?? "Collection is empty. Expected exactly one element.");
        }

        var item = enumerator.Current;
        if (!enumerator.MoveNext())
        {
            return item;
        }
        if (message is not null)
        {
            throw new AssertionFailedException(message);
        }

        if (!collection.TryGetNonEnumeratedCount(out var count))
        {
            throw new AssertionFailedException("Collection contains at least 2 elements. Expected exactly one element.");
        }
        throw new AssertionFailedException($"Collection contains {count} elements. Expected exactly one element.");
    }

    /// <summary>
    /// Verifies that a collection contains exactly one element matching a predicate.
    /// </summary>
    /// <typeparam name="T">The type of elements in the collection.</typeparam>
    /// <param name="collection">The collection to search.</param>
    /// <param name="filter">The predicate to match elements against.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <returns>The single element matching the predicate.</returns>
    /// <exception cref="AssertionFailedException">Thrown when the collection does not contain exactly one element matching the predicate.</exception>
    public static T Single<T>(IEnumerable<T> collection, Predicate<T> filter, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(filter);

        T? matchingItem = default;
        var hasMatch = false;
        var multipleMatches = false;

        foreach (var item in collection)
        {
            if (filter(item))
            {
                if (hasMatch)
                {
                    multipleMatches = true;
                    break;
                }
                matchingItem = item;
                hasMatch = true;
            }
        }

        if (!hasMatch)
        {
            throw new AssertionFailedException(
                message ?? "Collection does not contain an element matching the predicate. Expected exactly one matching element.");
        }

        if (multipleMatches)
        {
            throw new AssertionFailedException(
                message ?? "Collection contains multiple elements matching the predicate. Expected exactly one matching element.");
        }

        return matchingItem!;
    }

    /// <summary>
    /// Verifies that a collection is empty.
    /// </summary>
    /// <param name="collection">The collection to verify.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the collection is not empty.</exception>
    public static void Empty(IEnumerable collection, string? message = null)
    {
        CheckEmptiness(collection, expectEmpty: true, message);
    }

    /// <summary>
    /// Verifies that a collection is not empty.
    /// </summary>
    /// <param name="collection">The collection to verify.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the collection is empty.</exception>
    public static void NotEmpty(IEnumerable collection, string? message = null)
    {
        CheckEmptiness(collection, expectEmpty: false, message);
    }

    private static void CheckEmptiness(IEnumerable collection, bool expectEmpty, string? message)
    {
        ArgumentNullException.ThrowIfNull(collection);

        var enumerator = collection.GetEnumerator();
        Exception? failure = null;
        try
        {
            if (enumerator.MoveNext() == expectEmpty)
            {
                throw new AssertionFailedException(message ?? (expectEmpty
                    ? "Collection is not empty. Expected empty collection."
                    : "Collection is empty. Expected non-empty collection."));
            }
        }
        catch (Exception ex)
        {
            failure = ex;
            throw;
        }
        finally
        {
            try
            {
                (enumerator as IDisposable)?.Dispose();
            }
            catch (Exception cleanup) when (failure is not null)
            {
                throw new AggregateException(failure, cleanup);
            }
        }
    }

    /// <summary>
    /// Verifies that two collections contain the same elements in any order.
    /// </summary>
    /// <typeparam name="T">The type of elements in the collections.</typeparam>
    /// <param name="expected">The expected collection.</param>
    /// <param name="actual">The actual collection.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the collections are not equivalent.</exception>
    public static void Equivalent<T>(IEnumerable<T> expected, IEnumerable<T> actual, string? message = null)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);

        var counts = new Dictionary<T, int>(EqualityComparer<T>.Default);
        var expectedCount = 0;
        foreach (var item in expected)
        {
            expectedCount++;
            CollectionsMarshal.GetValueRefOrAddDefault(counts, item, out _)++;
        }

        var actualCount = 0;
        var mismatch = false;
        foreach (var item in actual)
        {
            actualCount++;
            if (!mismatch)
            {
                ref var remaining = ref CollectionsMarshal.GetValueRefOrAddDefault(counts, item, out _);
                mismatch = remaining-- == 0;
            }
        }

        if (expectedCount != actualCount)
        {
            throw new AssertionFailedException(
                message ?? $"Collections have different counts. Expected: {expectedCount}; Actual: {actualCount}");
        }
        if (mismatch)
        {
            throw new AssertionFailedException(message ?? "Collections are not equivalent.");
        }
    }

    /// <summary>
    /// Verifies that all elements of a subset collection are present in a superset collection.
    /// </summary>
    /// <typeparam name="T">The type of elements in the collections.</typeparam>
    /// <param name="subset">The collection that should be a subset.</param>
    /// <param name="superset">The collection that should be a superset.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the subset is not contained in the superset.</exception>
    public static void Subset<T>(IEnumerable<T> subset, IEnumerable<T> superset, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(subset);
        ArgumentNullException.ThrowIfNull(superset);

        var supersetSet = new HashSet<T>(superset, EqualityComparer<T>.Default);

        foreach (var item in subset)
        {
            if (!supersetSet.Contains(item))
            {
                if (message is null)
                {
                    string value = DescribeValue(item);
                    string display = item is string ? value : $"'{value}'";
                    message = $"Subset contains element {display} not found in superset.";
                }
                throw new AssertionFailedException(message);
            }
        }
    }

    /// <summary>
    /// Verifies that two collections have no common elements.
    /// </summary>
    /// <typeparam name="T">The type of elements in the collections.</typeparam>
    /// <param name="collection1">The first collection.</param>
    /// <param name="collection2">The second collection.</param>
    /// <param name="message">Optional custom message to display if the assertion fails.</param>
    /// <exception cref="AssertionFailedException">Thrown when the collections have common elements.</exception>
    public static void Disjoint<T>(IEnumerable<T> collection1, IEnumerable<T> collection2, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(collection1);
        ArgumentNullException.ThrowIfNull(collection2);

        var set1 = new HashSet<T>(collection1, EqualityComparer<T>.Default);

        foreach (var item in collection2)
        {
            if (set1.Contains(item))
            {
                throw new AssertionFailedException(
                    message ?? $"Collections have common element: {DescribeValue(item)}");
            }
        }
    }
}
