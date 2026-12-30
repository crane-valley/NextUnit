using System.Buffers.Binary;
using System.IO.Compression;

namespace NextUnit.ReleaseVerify.Tests;

public sealed class RepositorySignatureVerifierTests
{
    private const string NuGetServiceIndex = "https://api.nuget.org/v3/index.json";
    private const string OtherServiceIndex = "https://pkgs.example.invalid/v3/index.json";

    // A real commitment type without a meaning for NuGet, standing in for a value added later.
    private const string UnknownCommitmentTypeOid = "1.2.840.113549.1.9.16.6.3";

    [Fact]
    public void PublishedSignatureNamesTheNuGetOrgServiceIndex()
    {
        RepositorySignatureVerifier.VerifySignatureBlob(PackageFixture.ReadPublishedSignature(), NuGetServiceIndex);
    }

    [Fact]
    public void PublishedSignatureIsRejectedForAnotherServiceIndex()
    {
        ReleaseVerifyException exception = Assert.Throws<ReleaseVerifyException>(
            () => RepositorySignatureVerifier.VerifySignatureBlob(PackageFixture.ReadPublishedSignature(), OtherServiceIndex));

        Assert.Contains(NuGetServiceIndex, exception.Message);
        Assert.Contains(OtherServiceIndex, exception.Message);
    }

    [Fact]
    public void PackageCarryingThePublishedSignaturePasses()
    {
        string package = PackageFixture.CreatePackage(PackageFixture.ReadPublishedSignature());
        try
        {
            RepositorySignatureVerifier.Verify(package, NuGetServiceIndex);
        }
        finally
        {
            File.Delete(package);
        }
    }

    [Fact]
    public void PackageWithoutASignatureEntryFails()
    {
        string package = PackageFixture.CreatePackage(signatureBlob: null);
        try
        {
            ReleaseVerifyException exception = Assert.Throws<ReleaseVerifyException>(
                () => RepositorySignatureVerifier.Verify(package, NuGetServiceIndex));

            Assert.Contains(RepositorySignatureVerifier.SignatureEntryName, exception.Message);
        }
        finally
        {
            File.Delete(package);
        }
    }

    [Fact]
    public void PackageThatFailsWhileTheSignatureEntryIsReadFails()
    {
        string package = CreatePackageWithUnreadableSignatureEntry();
        try
        {
            // The case proves something only while the archive opens and names the entry.
            using (ZipArchive archive = ZipFile.OpenRead(package))
            {
                Assert.Equal(
                    RepositorySignatureVerifier.SignatureEntryName,
                    Assert.Single(archive.Entries).FullName);
            }

            ReleaseVerifyException exception = Assert.Throws<ReleaseVerifyException>(
                () => RepositorySignatureVerifier.Verify(package, NuGetServiceIndex));

            Assert.Contains("cannot be read as a zip archive", exception.Message);
        }
        finally
        {
            File.Delete(package);
        }
    }

    [Fact]
    public void RepositorySignerWithoutTheServiceIndexAttributeFails()
    {
        byte[] blob = SignatureBlobBuilder.Build(SignatureBlobBuilder.Repository());

        ReleaseVerifyException exception = Assert.Throws<ReleaseVerifyException>(
            () => RepositorySignatureVerifier.VerifySignatureBlob(blob, NuGetServiceIndex));

        Assert.Contains("no nuget-v3-service-index-url attribute", exception.Message);
    }

    [Fact]
    public void RepositorySignerWithTwoServiceIndexValuesFails()
    {
        byte[] blob = SignatureBlobBuilder.Build(
            SignatureBlobBuilder.Repository(NuGetServiceIndex, NuGetServiceIndex));

        ReleaseVerifyException exception = Assert.Throws<ReleaseVerifyException>(
            () => RepositorySignatureVerifier.VerifySignatureBlob(blob, NuGetServiceIndex));

        Assert.Contains("2 values, not exactly one", exception.Message);
    }

    [Fact]
    public void SignerWithoutACommitmentTypeIsUnknown()
    {
        byte[] blob = SignatureBlobBuilder.Build(new SignerSpec([], [NuGetServiceIndex]));

        ReleaseVerifyException exception = Assert.Throws<ReleaseVerifyException>(
            () => RepositorySignatureVerifier.VerifySignatureBlob(blob, NuGetServiceIndex));

        Assert.Contains("unknown signature type", exception.Message);
    }

    [Fact]
    public void SignerClaimingBothCommitmentTypesFails()
    {
        byte[] blob = SignatureBlobBuilder.Build(new SignerSpec(
            [SignatureBlobBuilder.ProofOfOriginOid, SignatureBlobBuilder.ProofOfReceiptOid],
            [NuGetServiceIndex]));

        ReleaseVerifyException exception = Assert.Throws<ReleaseVerifyException>(
            () => RepositorySignatureVerifier.VerifySignatureBlob(blob, NuGetServiceIndex));

        Assert.Contains("both proof-of-origin and proof-of-receipt", exception.Message);
    }

    [Fact]
    public void UnknownCommitmentTypeAlongsideProofOfReceiptStaysRepository()
    {
        byte[] blob = SignatureBlobBuilder.Build(new SignerSpec(
            [SignatureBlobBuilder.ProofOfReceiptOid, UnknownCommitmentTypeOid],
            [NuGetServiceIndex]));

        RepositorySignatureVerifier.VerifySignatureBlob(blob, NuGetServiceIndex);
    }

    [Fact]
    public void AuthorSignerWithOneRepositoryCountersignaturePasses()
    {
        byte[] blob = SignatureBlobBuilder.Build(
            SignatureBlobBuilder.Author(),
            SignatureBlobBuilder.Repository(NuGetServiceIndex));

        RepositorySignatureVerifier.VerifySignatureBlob(blob, NuGetServiceIndex);
    }

    [Fact]
    public void ServiceIndexOnTheAuthorSignerAloneDoesNotCount()
    {
        byte[] blob = SignatureBlobBuilder.Build(
            SignatureBlobBuilder.Author(NuGetServiceIndex),
            SignatureBlobBuilder.Repository());

        ReleaseVerifyException exception = Assert.Throws<ReleaseVerifyException>(
            () => RepositorySignatureVerifier.VerifySignatureBlob(blob, NuGetServiceIndex));

        Assert.Contains("no nuget-v3-service-index-url attribute", exception.Message);
    }

    [Fact]
    public void AuthorSignerWithTwoRepositoryCountersignaturesFails()
    {
        byte[] blob = SignatureBlobBuilder.Build(
            SignatureBlobBuilder.Author(),
            SignatureBlobBuilder.Repository(NuGetServiceIndex),
            SignatureBlobBuilder.Repository(NuGetServiceIndex));

        ReleaseVerifyException exception = Assert.Throws<ReleaseVerifyException>(
            () => RepositorySignatureVerifier.VerifySignatureBlob(blob, NuGetServiceIndex));

        Assert.Contains("2 repository countersignatures", exception.Message);
    }

    // The central directory stays intact, so only reading the entry fails.
    private static string CreatePackageWithUnreadableSignatureEntry()
    {
        string path = Path.Combine(Path.GetTempPath(), $"nextunit-release-verify-{Guid.NewGuid():N}.nupkg");
        using (ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using Stream signature = archive.CreateEntry(RepositorySignatureVerifier.SignatureEntryName).Open();
            signature.Write(new byte[256]);
        }

        byte[] bytes = File.ReadAllBytes(path);

        // The payload follows a header of 30 bytes plus the two lengths that the header carries.
        int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(26));
        int extraLength = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(28));
        int payloadStart = 30 + nameLength + extraLength;

        // Deflate reserves block type 3, so every decoder rejects it. Flipping other bytes might still decode.
        bytes[payloadStart] |= 0b0000_0110;
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
