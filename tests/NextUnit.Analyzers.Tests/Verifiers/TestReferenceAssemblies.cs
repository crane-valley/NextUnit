using Microsoft.CodeAnalysis.Testing;

namespace NextUnit.Analyzers.Tests.Verifiers;

internal static class TestReferenceAssemblies
{
    private static readonly Lazy<ReferenceAssemblies> _net10 = new(CreateNet10);

    public static ReferenceAssemblies Net10 => _net10.Value;

    private static ReferenceAssemblies CreateNet10()
    {
        return new ReferenceAssemblies(
            "net10.0",
            new PackageIdentity("Microsoft.NETCore.App.Ref", "10.0.0"),
            Path.Combine("ref", "net10.0"));
    }
}
