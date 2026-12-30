using System.Formats.Asn1;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;

namespace NextUnit.ReleaseVerify;

internal static class RepositorySignatureVerifier
{
    internal const string SignatureEntryName = ".signature.p7s";

    private const string CommitmentTypeIndicationOid = "1.2.840.113549.1.9.16.2.16";
    private const string ProofOfOriginOid = "1.2.840.113549.1.9.16.6.1";
    private const string ProofOfReceiptOid = "1.2.840.113549.1.9.16.6.2";
    private const string ServiceIndexUrlOid = "1.3.6.1.4.1.311.84.2.1.1.1";

    private enum SignatureKind
    {
        Unknown,
        Author,
        Repository,
    }

    internal static void Verify(string packagePath, string expectedServiceIndex)
    {
        VerifySignatureBlob(ReadSignatureEntry(packagePath), expectedServiceIndex);
    }

    internal static void VerifySignatureBlob(byte[] signatureBlob, string expectedServiceIndex)
    {
        SignedCms signedCms = new();
        try
        {
            signedCms.Decode(signatureBlob);
        }
        catch (CryptographicException ex)
        {
            throw new ReleaseVerifyException(
                $"has a {SignatureEntryName} that does not decode as a CMS SignedData blob ({ex.Message})",
                ex);
        }

        string observedServiceIndex = ReadServiceIndexUrl(SelectRepositorySigner(signedCms));
        if (!string.Equals(observedServiceIndex, expectedServiceIndex, StringComparison.Ordinal))
        {
            throw new ReleaseVerifyException(
                $"is repository signed for service index '{observedServiceIndex}', not '{expectedServiceIndex}'");
        }
    }

    private static byte[] ReadSignatureEntry(string packagePath)
    {
        // The central directory is decoded lazily, so a corrupt archive can throw after the open.
        try
        {
            using ZipArchive archive = ZipFile.OpenRead(packagePath);

            // Which of several entries with one name a reader returns is implementation defined.
            List<ZipArchiveEntry> matches = [];
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (string.Equals(entry.FullName, SignatureEntryName, StringComparison.Ordinal))
                {
                    matches.Add(entry);
                }
            }

            if (matches.Count == 0)
            {
                throw new ReleaseVerifyException(
                    $"contains no {SignatureEntryName} entry, so it carries no signature at all");
            }

            if (matches.Count > 1)
            {
                throw new ReleaseVerifyException(
                    $"contains {matches.Count} {SignatureEntryName} entries; a signed package has exactly 1");
            }

            using Stream entryStream = matches[0].Open();
            using MemoryStream buffer = new();
            entryStream.CopyTo(buffer);
            return buffer.ToArray();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new ReleaseVerifyException($"cannot be read as a zip archive ({ex.Message})", ex);
        }
    }

    private static SignerInfo SelectRepositorySigner(SignedCms signedCms)
    {
        SignerInfoCollection signers = signedCms.SignerInfos;
        if (signers.Count != 1)
        {
            throw new ReleaseVerifyException(
                $"has {signers.Count} primary signers; a NuGet package signature has exactly 1");
        }

        SignerInfo primary = signers[0];
        switch (ClassifySigner(primary))
        {
            case SignatureKind.Repository:
                return primary;

            case SignatureKind.Author:
                return SelectRepositoryCountersigner(primary);

            default:
                throw new ReleaseVerifyException(
                    "has a primary signer of unknown signature type: its commitment-type-indication attribute "
                    + $"({CommitmentTypeIndicationOid}) names neither proof-of-origin nor proof-of-receipt");
        }
    }

    private static SignerInfo SelectRepositoryCountersigner(SignerInfo authorSigner)
    {
        // On an author-signed package the repository signature is a countersignature. Other countersigners are
        // skipped, because only the repository ones are counted.
        List<SignerInfo> repositoryCountersigners = [];
        foreach (SignerInfo counterSigner in authorSigner.CounterSignerInfos)
        {
            if (ClassifySigner(counterSigner) == SignatureKind.Repository)
            {
                repositoryCountersigners.Add(counterSigner);
            }
        }

        if (repositoryCountersigners.Count != 1)
        {
            throw new ReleaseVerifyException(
                $"is author signed and carries {repositoryCountersigners.Count} repository countersignatures; exactly 1 is required");
        }

        return repositoryCountersigners[0];
    }

    private static SignatureKind ClassifySigner(SignerInfo signer)
    {
        // As in NuGet's AttributeUtility: unknown IDs are ignored, and the two known ones contradict each other.
        bool proofOfOrigin = false;
        bool proofOfReceipt = false;
        foreach (CryptographicAttributeObject attribute in signer.SignedAttributes)
        {
            if (!string.Equals(attribute.Oid.Value, CommitmentTypeIndicationOid, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (AsnEncodedData value in attribute.Values)
            {
                string commitmentTypeId = DecodeCommitmentTypeId(value.RawData);
                if (string.Equals(commitmentTypeId, ProofOfOriginOid, StringComparison.Ordinal))
                {
                    proofOfOrigin = true;
                }
                else if (string.Equals(commitmentTypeId, ProofOfReceiptOid, StringComparison.Ordinal))
                {
                    proofOfReceipt = true;
                }
            }
        }

        if (proofOfOrigin && proofOfReceipt)
        {
            throw new ReleaseVerifyException(
                "has a signer whose commitment-type-indication attribute claims both proof-of-origin and proof-of-receipt");
        }

        if (proofOfOrigin)
        {
            return SignatureKind.Author;
        }

        if (proofOfReceipt)
        {
            return SignatureKind.Repository;
        }

        return SignatureKind.Unknown;
    }

    private static string DecodeCommitmentTypeId(byte[] attributeValue)
    {
        AsnReader reader;
        string commitmentTypeId;
        try
        {
            reader = new AsnReader(attributeValue, AsnEncodingRules.DER);
            // An optional qualifier may follow the ID, so the rest of the sequence is not inspected.
            commitmentTypeId = reader.ReadSequence().ReadObjectIdentifier();
        }
        catch (AsnContentException ex)
        {
            throw new ReleaseVerifyException(
                "has a commitment-type-indication value that is not a DER SEQUENCE opening with an object "
                + $"identifier ({ex.Message})",
                ex);
        }

        if (reader.HasData)
        {
            throw new ReleaseVerifyException(
                "has a commitment-type-indication value with trailing data after its SEQUENCE");
        }

        return commitmentTypeId;
    }

    private static string ReadServiceIndexUrl(SignerInfo repositorySigner)
    {
        // The collection merges all instances of one OID, so the rule shows only as one total count.
        List<AsnEncodedData> values = [];
        foreach (CryptographicAttributeObject attribute in repositorySigner.SignedAttributes)
        {
            if (!string.Equals(attribute.Oid.Value, ServiceIndexUrlOid, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (AsnEncodedData value in attribute.Values)
            {
                values.Add(value);
            }
        }

        if (values.Count == 0)
        {
            throw new ReleaseVerifyException(
                $"has a repository signer carrying no nuget-v3-service-index-url attribute ({ServiceIndexUrlOid})");
        }

        if (values.Count > 1)
        {
            throw new ReleaseVerifyException(
                "has a repository signer whose nuget-v3-service-index-url attribute carries "
                + $"{values.Count} values, not exactly one");
        }

        return DecodeServiceIndexUrl(values[0].RawData);
    }

    internal static string DecodeServiceIndexUrl(byte[] attributeValue)
    {
        AsnReader reader;
        string serviceIndexUrl;
        try
        {
            reader = new AsnReader(attributeValue, AsnEncodingRules.DER);
            serviceIndexUrl = reader.ReadCharacterString(UniversalTagNumber.IA5String);
        }
        catch (AsnContentException ex)
        {
            throw new ReleaseVerifyException(
                $"has a nuget-v3-service-index-url value that is not a DER IA5String ({ex.Message})",
                ex);
        }

        if (reader.HasData)
        {
            // AsnReader.ThrowIfNotEmpty does not name the attribute, and this text is read from a release log.
            throw new ReleaseVerifyException(
                "has a nuget-v3-service-index-url value with trailing data after its IA5String");
        }

        return serviceIndexUrl;
    }
}
