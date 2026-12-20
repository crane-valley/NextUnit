using System.IO.Compression;

namespace NextUnit.ReleaseVerify.Tests;

internal static class PackageFixture
{
    internal static byte[] ReadPublishedSignature()
    {
        return File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "nextunit.3.0.0.signature.p7s"));
    }

    internal static string CreatePackage(byte[]? signatureBlob)
    {
        string path = Path.Combine(Path.GetTempPath(), $"nextunit-release-verify-{Guid.NewGuid():N}.nupkg");
        using (ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using (Stream nuspec = archive.CreateEntry("NextUnit.nuspec").Open())
            {
                nuspec.Write("<package />"u8);
            }

            if (signatureBlob is not null)
            {
                using Stream signature = archive.CreateEntry(RepositorySignatureVerifier.SignatureEntryName).Open();
                signature.Write(signatureBlob);
            }
        }

        return path;
    }
}
