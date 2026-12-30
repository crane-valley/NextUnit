using System.Reflection;

namespace NextUnit.Platform;

internal static class PlatformVersion
{
    public static string Value { get; } = Resolve();

    private static string Resolve()
    {
        var assembly = typeof(PlatformVersion).Assembly;

        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        if (!string.IsNullOrEmpty(informational))
        {
            // SourceLink and CI builds append "+<commit sha>".
            var metadataStart = informational.IndexOf('+');
            return metadataStart < 0 ? informational : informational[..metadataStart];
        }

        return assembly.GetName().Version?.ToString() ?? "0.0.0";
    }
}
