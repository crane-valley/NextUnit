using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using NextUnit.Core;

namespace NextUnit.Internal;

[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class GeneratedTestClass
{
    internal const DynamicallyAccessedMemberTypes DataSourceMembers =
        DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods |
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties |
        DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields;

    private const DynamicallyAccessedMemberTypes TestClassMembers =
        DynamicallyAccessedMemberTypes.PublicConstructors | DataSourceMembers;

    protected GeneratedTestClass(
        [DynamicallyAccessedMembers(TestClassMembers)]
        Type testClass) => TestClass = testClass;

    [DynamicallyAccessedMembers(TestClassMembers)]
    internal Type TestClass { get; }

    public virtual LifecycleInfo Lifecycle => LifecycleInfo.None;

    public virtual object CreateInstance(ITestOutput output, ITestContext context) => null!;

    public virtual Task InvokeAsync(int call, object instance, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public virtual Task InvokeAsync(int call, object instance, object?[] arguments, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public virtual object?[] GetArguments(int call) => [];

    public virtual RetryPolicyFactoryDelegate? GetRetryPolicyFactory(int method) => null;

    public virtual Func<string?>? GetSkipCondition(int method) => null;

    [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public virtual Type? GetDisplayNameFormatter(int method) => null;

    public virtual object? GetSource(int index) => null;

    public virtual IAsyncEnumerable<object?> GetAsyncSource(int index, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public virtual IEnumerable<object?>? ReadRows(int index, object source) => null;

    [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DataSourceMembers)]
    public virtual Type GetSourceType(int index) => typeof(object);
}
