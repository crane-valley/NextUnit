using System.Formats.Asn1;

namespace NextUnit.ReleaseVerify.Tests;

// SignedCms rejects broken ASN.1 while signing, so a malformed value cannot be reached end to end.
public sealed class ServiceIndexUrlDecoderTests
{
    private const string NuGetServiceIndex = "https://api.nuget.org/v3/index.json";

    [Fact]
    public void ReadsAnIa5String()
    {
        byte[] value = SignatureBlobBuilder.EncodeCharacterString(UniversalTagNumber.IA5String, NuGetServiceIndex);

        Assert.Equal(NuGetServiceIndex, RepositorySignatureVerifier.DecodeServiceIndexUrl(value));
    }

    [Fact]
    public void RejectsTrailingDataAfterTheIa5String()
    {
        byte[] ia5String = SignatureBlobBuilder.EncodeCharacterString(UniversalTagNumber.IA5String, NuGetServiceIndex);
        byte[] derNull = [0x05, 0x00];
        byte[] value = [.. ia5String, .. derNull];

        ReleaseVerifyException exception = Assert.Throws<ReleaseVerifyException>(
            () => RepositorySignatureVerifier.DecodeServiceIndexUrl(value));

        Assert.Contains("trailing data", exception.Message);
    }

    [Fact]
    public void RejectsANonIa5StringTag()
    {
        byte[] value = SignatureBlobBuilder.EncodeCharacterString(UniversalTagNumber.UTF8String, NuGetServiceIndex);

        ReleaseVerifyException exception = Assert.Throws<ReleaseVerifyException>(
            () => RepositorySignatureVerifier.DecodeServiceIndexUrl(value));

        Assert.Contains("not a DER IA5String", exception.Message);
    }
}
