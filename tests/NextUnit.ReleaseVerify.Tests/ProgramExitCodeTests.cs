namespace NextUnit.ReleaseVerify.Tests;

/// <summary>
/// Pins the release workflow exit codes for success (0), verification failure (1) and usage errors (2).
/// </summary>
/// <remarks>
/// The workflow only needs non-zero to fail the release, so these cases matter for what an operator
/// concludes from a red log rather than for whether it goes red. A usage error reported as 1 would
/// read as a defective published package.
/// </remarks>
public sealed class ProgramExitCodeTests
{
    private const string NuGetServiceIndex = "https://api.nuget.org/v3/index.json";

    [Theory]
    [InlineData("   ", NuGetServiceIndex)]
    [InlineData("first.nupkg", " \t")]
    public void BlankValuesAreUsageErrors(string package, string serviceIndex)
    {
        Assert.Equal(2, Program.Main([
            "verify-repository-signature",
            "--package", package,
            "--expected-service-index", serviceIndex]));
    }

    [Fact]
    public void RepeatedPackageOptionIsAUsageError()
    {
        Assert.Equal(
            2,
            Program.Main([
                "verify-repository-signature",
                "--package", "first.nupkg",
                "--package", "second.nupkg",
                "--expected-service-index", NuGetServiceIndex]));
    }

    [Fact]
    public void RepeatedServiceIndexOptionIsAUsageError()
    {
        Assert.Equal(
            2,
            Program.Main([
                "verify-repository-signature",
                "--package", "first.nupkg",
                "--expected-service-index", NuGetServiceIndex,
                "--expected-service-index", "https://pkgs.example.invalid/v3/index.json"]));
    }

    [Fact]
    public void UnknownOptionIsAUsageError()
    {
        Assert.Equal(
            2,
            Program.Main([
                "verify-repository-signature",
                "--package", "first.nupkg",
                "--expected-service-index", NuGetServiceIndex,
                "--force", "yes"]));
    }

    [Fact]
    public void MissingServiceIndexIsAUsageError()
    {
        Assert.Equal(2, Program.Main(["verify-repository-signature", "--package", "first.nupkg"]));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void PublishedSignatureSucceedsAndUnsignedPackageFails(bool signed, int expectedExitCode)
    {
        string package = PackageFixture.CreatePackage(signed ? PackageFixture.ReadPublishedSignature() : null);
        try
        {
            Assert.Equal(
                expectedExitCode,
                Program.Main([
                    "verify-repository-signature",
                    "--package", package,
                    "--expected-service-index", NuGetServiceIndex]));
        }
        finally
        {
            File.Delete(package);
        }
    }

    [Fact]
    public void AnUnreadablePackageIsAVerificationFailure()
    {
        string package = Path.Combine(Path.GetTempPath(), $"nextunit-release-verify-{Guid.NewGuid():N}.nupkg");
        File.WriteAllBytes(package, [0x4e, 0x6f, 0x74, 0x5a, 0x69, 0x70]);
        try
        {
            Assert.Equal(
                1,
                Program.Main([
                    "verify-repository-signature",
                    "--package", package,
                    "--expected-service-index", NuGetServiceIndex]));
        }
        finally
        {
            File.Delete(package);
        }
    }
}
