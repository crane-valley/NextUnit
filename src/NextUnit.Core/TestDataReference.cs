using NextUnit.Internal;

namespace NextUnit;

/// <summary>
/// Describes a versioned row without reading the test input during discovery.
/// </summary>
/// <typeparam name="T">The test input. Tuples and values assignable to <c>object[]</c> expand into separate arguments.</typeparam>
/// <remarks>
/// Return these references from a <see cref="TestDataAttribute"/> member or a class data source.
/// The key and version are public parts of the test UID. Keep them and the other metadata non-sensitive.
/// The loader must remain usable after the index enumerator has been disposed. Each run reads a selected
/// reference once, sharing its value across repeats and retries. Return immutable or thread-safe data.
/// </remarks>
public sealed class TestDataReference<T> : ITestDataReference
{
    private readonly Func<string, string, CancellationToken, ValueTask<TestDataValue<T>?>> _load;

    /// <summary>
    /// Creates a selectable row whose value is loaded only for execution.
    /// </summary>
    /// <param name="key">A unique, case-sensitive key within the source.</param>
    /// <param name="version">A public revision that changes when the input changes.</param>
    /// <param name="load">Reads by key and version with the run token. Return the actual identity and value, or null if absent.</param>
    /// <param name="displayName">A public name for filtering and reports. Defaults to the key.</param>
    /// <param name="categories">Categories added to the test.</param>
    /// <param name="tags">Tags added to the test.</param>
    /// <param name="skipReason">An optional reason to skip the row without reading it.</param>
    public TestDataReference(
        string key,
        string version,
        Func<string, string, CancellationToken, ValueTask<TestDataValue<T>?>> load,
        string? displayName = null,
        IEnumerable<string>? categories = null,
        IEnumerable<string>? tags = null,
        string? skipReason = null)
    {
        Key = TestDataRowMetadata.ValidateIdentity(key, nameof(key));
        Version = TestDataRowMetadata.ValidateIdentity(version, nameof(version));
        ArgumentNullException.ThrowIfNull(load);
        _load = load;
        DisplayName = TestDataRowMetadata.ValidateOptionalText(displayName, nameof(displayName)) ?? key;
        Categories = TestDataRowMetadata.ValidateLabels(categories, nameof(categories));
        Tags = TestDataRowMetadata.ValidateLabels(tags, nameof(tags));
        SkipReason = TestDataRowMetadata.ValidateOptionalText(skipReason, nameof(skipReason));
    }

    /// <summary>Gets the public row key.</summary>
    public string Key { get; }

    /// <summary>Gets the public revision requested during execution.</summary>
    public string Version { get; }

    /// <summary>Gets the public display name, independent of the loaded value.</summary>
    public string DisplayName { get; }

    /// <summary>Gets the row categories.</summary>
    public IReadOnlyList<string> Categories { get; }

    /// <summary>Gets the row tags.</summary>
    public IReadOnlyList<string> Tags { get; }

    /// <summary>Gets the reason for skipping this row, if any.</summary>
    public string? SkipReason { get; }

    async ValueTask<object?[]> ITestDataReference.LoadArgumentsAsync(CancellationToken token)
    {
        var value = await _load(Key, Version, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (value is null)
        {
            throw new InvalidOperationException("The referenced test data was not found. Rediscover the tests.");
        }
        if (value.Key != Key || value.Version != Version)
        {
            throw new InvalidOperationException("The loaded test data has a different key or version. Rediscover the tests.");
        }
        return TestDataRowResolver.ConvertTypedDataToObjectArray(value.Data);
    }
}

/// <summary>
/// The value and actual identity read by a <see cref="TestDataReference{T}"/> loader.
/// </summary>
/// <typeparam name="T">The test input type.</typeparam>
public sealed class TestDataValue<T>
{
    /// <summary>Captures the identity reported by the data store and its input.</summary>
    /// <param name="key">The key returned by the store.</param>
    /// <param name="version">The revision returned by the store.</param>
    /// <param name="data">The value associated with that revision, which may itself be null.</param>
    public TestDataValue(string key, string version, T data)
    {
        Key = TestDataRowMetadata.ValidateIdentity(key, nameof(key));
        Version = TestDataRowMetadata.ValidateIdentity(version, nameof(version));
        Data = data;
    }

    /// <summary>Gets the actual key.</summary>
    public string Key { get; }

    /// <summary>Gets the actual revision.</summary>
    public string Version { get; }

    /// <summary>Gets the test input.</summary>
    public T Data { get; }
}

internal interface ITestDataReference
{
    public string Key { get; }
    public string Version { get; }
    public string DisplayName { get; }
    public IReadOnlyList<string> Categories { get; }
    public IReadOnlyList<string> Tags { get; }
    public string? SkipReason { get; }
    public ValueTask<object?[]> LoadArgumentsAsync(CancellationToken token);
}
