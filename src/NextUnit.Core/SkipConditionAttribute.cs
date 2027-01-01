namespace NextUnit;

/// <summary>
/// Base class for attributes that skip a test when a condition does not hold on the current machine.
/// </summary>
/// <remarks>
/// Every condition on the method, the methods it overrides, the class and its base classes applies.
/// NextUnit evaluates a condition once for each test method and run, before assembly setup, and creates the
/// attribute directly instead of by reflection. The attribute type must therefore be public or internal.
/// </remarks>
/// <example>
/// <code>
/// public sealed class WindowsOnlyAttribute : SkipConditionAttribute
/// {
///     public override string? GetSkipReason() =>
///         OperatingSystem.IsWindows() ? null : "Needs Windows.";
/// }
///
/// [Test]
/// [WindowsOnly]
/// public void ReadsTheRegistry() { }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public abstract class SkipConditionAttribute : Attribute
{
    /// <summary>
    /// Decides whether to skip the test. An exception reports the test as an error.
    /// </summary>
    /// <returns>The reason for skipping the test, or null to run it.</returns>
    public abstract string? GetSkipReason();
}
