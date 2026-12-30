namespace NextUnit.Generator.Helpers;

internal static class LifecycleScopeConstants
{
    public const int Test = 0;

    public const int Class = 1;

    public const int Assembly = 2;

    public const int Session = 3;
}

internal static class SharedTypeConstants
{
    public const int None = 0;

    public const int Keyed = 1;

    public const int PerClass = 2;

    public const int PerAssembly = 3;

    public const int PerSession = 4;
}
