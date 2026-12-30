using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using NextUnit.Core;

namespace NextUnit.Internal;

[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class GeneratedTestClass
{
    protected GeneratedTestClass(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods)]
        Type testClass) => TestClass = testClass;

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods)]
    internal Type TestClass { get; }

    public virtual LifecycleInfo Lifecycle => LifecycleInfo.None;

    public virtual object CreateInstance(ITestOutput output, ITestContext context) => null!;

    public abstract Task InvokeAsync(int call, object instance, CancellationToken cancellationToken);

    public virtual object?[] GetArguments(int call) => [];

    public virtual RetryPolicyFactoryDelegate? GetRetryPolicyFactory(int method) => null;

    [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public virtual Type? GetDisplayNameFormatter(int method) => null;
}
