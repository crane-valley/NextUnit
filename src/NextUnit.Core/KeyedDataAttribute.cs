using NextUnit.Shared;

namespace NextUnit;

/// <summary>
/// Registers one independently selectable case and passes its stable key to the test method.
/// </summary>
/// <remarks>
/// Apply one attribute per key alongside <see cref="TestAttribute"/>. The method takes a string
/// and an optional trailing <see cref="CancellationToken"/>. Load any data for the key inside the
/// test body, where normal selection, cancellation and retries apply. Keys appear in test IDs,
/// reports and optional indexes. Use non-sensitive labels and keep each case independent.
/// </remarks>
/// <example>
/// <code>
/// [Test, KeyedData("small"), KeyedData("large")]
/// public async Task CheckAsync(string key, CancellationToken token)
/// {
///     var data = await LoadAsync(key, token);
///     Assert.True(data.IsValid);
/// }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class KeyedDataAttribute : Attribute
{
    /// <summary>
    /// Initializes a case with a stable, case-sensitive key.
    /// </summary>
    /// <param name="key">One to 64 ASCII letters, digits, underscores or hyphens.</param>
    /// <exception cref="ArgumentException">The key is empty or outside the accepted format.</exception>
    public KeyedDataAttribute(string key)
    {
        if (!TestDataKey.IsValid(key))
        {
            throw new ArgumentException("Use 1 to 64 ASCII letters, digits, underscores or hyphens.", nameof(key));
        }

        Key = key;
    }

    /// <summary>
    /// Gets the case key supplied to the test and included in its UID.
    /// </summary>
    public string Key { get; }
}
