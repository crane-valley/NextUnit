namespace NextUnit.Platform.Tests;

internal sealed class EnvironmentVariableGuard : IDisposable
{
    private readonly string _name;
    private readonly string? _originalValue;

    private EnvironmentVariableGuard(string name, string? originalValue)
    {
        _name = name;
        _originalValue = originalValue;
    }

    public static EnvironmentVariableGuard Set(string name, string? value)
    {
        var guard = new EnvironmentVariableGuard(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
        return guard;
    }

    public void Dispose() => Environment.SetEnvironmentVariable(_name, _originalValue);
}
