using System.Reflection;

namespace NextUnit.Platform.Tests;

public sealed class PlatformVersionTests
{
    private static string ExpectedVersion()
    {
        var informational = typeof(NextUnitFramework).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        Assert.NotNull(informational);

        // Assert.NotNull carries no flow-analysis annotation.
        var version = informational ?? throw new InvalidOperationException(
            "AssemblyInformationalVersionAttribute is missing from NextUnit.Platform.");

        var metadataStart = version.IndexOf('+');
        return metadataStart < 0 ? version : version[..metadataStart];
    }

    [Test]
    public void PlatformVersion_MatchesAssemblyInformationalVersion()
    {
        Assert.Equal(ExpectedVersion(), PlatformVersion.Value);
    }

    [Test]
    public void CommandLineOptionsProviderVersion_MatchesAssemblyInformationalVersion()
    {
        var provider = new NextUnitCommandLineOptionsProvider();

        Assert.Equal(ExpectedVersion(), provider.Version);
    }

    [Test]
    [NotInParallel(FilterEnvironmentConstraint.Key)]
    public void FrameworkVersion_MatchesAssemblyInformationalVersion()
    {
        using var framework = FilterEnvironmentConstraint.CreateFramework();

        Assert.Equal(ExpectedVersion(), framework.Version);
    }

    [Test]
    public void PlatformVersion_CarriesNoBuildMetadata()
    {
        Assert.False(PlatformVersion.Value.Contains('+'));
    }
}
