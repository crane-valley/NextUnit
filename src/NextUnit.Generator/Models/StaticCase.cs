namespace NextUnit.Generator.Models;

internal sealed class StaticCase(
    TestMethodDescriptor test,
    TestLifecycleMethods lifecycleMethods,
    string id,
    string displayName,
    EquatableArray<ConstantValue>? arguments)
{
    public TestMethodDescriptor Test { get; } = test;
    public TestLifecycleMethods LifecycleMethods { get; } = lifecycleMethods;
    public string Id { get; } = id;
    public string DisplayName { get; } = displayName;
    public EquatableArray<ConstantValue>? Arguments { get; } = arguments;
}
