using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using NextUnit.Core;

namespace NextUnit.Internal;

/// <summary>
/// Makes the typed calls for one class of a generated test plan.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class GeneratedTestClass
{
    private static readonly LifecycleInfo _noHooks = new();

    /// <summary>Initializes the calls for a test class.</summary>
    protected GeneratedTestClass(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods)]
        Type testClass) => TestClass = testClass;

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods)]
    internal Type TestClass { get; }

    /// <summary>Gets the test-scoped and class-scoped hooks.</summary>
    public virtual LifecycleInfo Lifecycle => _noHooks;

    /// <summary>Creates a test class instance.</summary>
    public virtual object CreateInstance(ITestOutput output, ITestContext context) => null!;

    /// <summary>Runs one test method with its declared arguments.</summary>
    public abstract Task InvokeAsync(int call, object instance, CancellationToken cancellationToken);

    /// <summary>Creates a new array with the arguments of one call.</summary>
    public virtual object?[] GetArguments(int call) => [];

    /// <summary>Gets the retry policy factory of one method.</summary>
    public virtual RetryPolicyFactoryDelegate? GetRetryPolicyFactory(int method) => null;

    /// <summary>Gets the display name formatter type of one method.</summary>
    [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public virtual Type? GetDisplayNameFormatter(int method) => null;
}
