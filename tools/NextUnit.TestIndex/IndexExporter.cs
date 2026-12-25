using System.Globalization;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace NextUnit.TestIndex;

internal static class IndexExporter
{
    // Only export reads PE metadata. Callers must supply a trusted, managed build output.
    public static IndexDocument Export(Stream assembly, string digest)
    {
        using var pe = new PEReader(assembly, PEStreamOptions.LeaveOpen);
        if (!pe.HasMetadata)
        {
            throw new InvalidDataException("Expected a managed test assembly.");
        }

        var metadata = pe.GetMetadataReader();
        foreach (var handle in metadata.TypeDefinitions)
        {
            var type = metadata.GetTypeDefinition(handle);
            if (!metadata.StringComparer.Equals(type.Namespace, "NextUnit.Generated")
                || !metadata.StringComparer.Equals(type.Name, "GeneratedTestRegistry") || type.IsNested)
            {
                continue;
            }

            foreach (var fieldHandle in type.GetFields())
            {
                var field = metadata.GetFieldDefinition(fieldHandle);
                if (metadata.StringComparer.Equals(field.Name, "TestIndexV1") && !field.GetDefaultValue().IsNil)
                {
                    var constant = metadata.GetConstant(field.GetDefaultValue());
                    var blob = metadata.GetBlobReader(constant.Value);
                    if (constant.TypeCode != ConstantTypeCode.String || blob.Length > IndexDocument.MaxBytes || blob.Length % 2 != 0)
                    {
                        throw new InvalidDataException("Invalid or oversized registry index.");
                    }

                    return Parse(blob.ReadUTF16(blob.Length), digest);
                }
            }
        }

        throw new InvalidDataException("No v1 test index. Rebuild with NextUnitGenerateTestIndex=true.");
    }

    private static IndexDocument Parse(string value, string digest)
    {
        var entries = new List<IndexEntry>();
        var sources = new HashSet<IndexEntry>();
        var remaining = value.AsSpan();
        while (!remaining.IsEmpty)
        {
            var end = remaining.IndexOf('\n');
            if (end < 6 || entries.Count == IndexDocument.MaxCases)
            {
                throw new InvalidDataException("Invalid or oversized registry index.");
            }

            var line = remaining[..end];
            remaining = remaining[(end + 1)..];
            var colon = line.IndexOf(':');
            if (colon < 4 || line[1] is not ('0' or '1') || line[2] is not ('0' or '1')
                || !int.TryParse(line[3..colon], NumberStyles.None, CultureInfo.InvariantCulture, out var repeat))
            {
                throw new InvalidDataException("Invalid registry entry.");
            }

            var kind = line[0] switch
            {
                'S' => "case",
                'D' => "member",
                'C' => "class",
                'P' => "combined",
                _ => throw new InvalidDataException("Unknown registry entry."),
            };
            var entry = new IndexEntry(kind, line[(colon + 1)..].ToString(), repeat, line[1] == '1', line[2] == '1');
            // Dynamic overloads with the same flags can share a single unresolved marker.
            if (kind == "case" || sources.Add(entry))
            {
                entries.Add(entry);
            }
        }

        return new IndexDocument(IndexDocument.Version, digest, [.. entries]);
    }
}
