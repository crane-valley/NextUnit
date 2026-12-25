using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NextUnit.TestIndex;

internal sealed record IndexEntry(string Kind, string Key, int Repeat, bool Explicit, bool Skipped)
{
    public bool Matches(string uid)
    {
        if (Repeat == 0)
        {
            return uid == Key;
        }

        if (uid.Length <= Key.Length + 1 || uid[Key.Length] != '#' || !uid.StartsWith(Key, StringComparison.Ordinal))
        {
            return false;
        }

        var suffix = uid.AsSpan(Key.Length + 1);
        return int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            && index >= 0 && index < Repeat && suffix.SequenceEqual(index.ToString(CultureInfo.InvariantCulture));
    }
}

internal sealed record IndexDocument(int Schema, string ArtifactSha256, IndexEntry[] Entries)
{
    internal const int Version = 1;
    internal const int MaxBytes = 4 * 1024 * 1024;
    internal const int MaxCases = 50_000;
    internal const int MaxKeyLength = 4096;

    private static readonly JsonSerializerOptions _options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        MaxDepth = 5,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    public static IndexDocument Read(Stream stream, string digest)
    {
        var length = stream.Length;
        if (length is <= 0 or > MaxBytes)
        {
            throw new InvalidDataException("Invalid index size.");
        }

        var data = new byte[(int)length];
        stream.ReadExactly(data);
        if (stream.ReadByte() != -1)
        {
            throw new InvalidDataException("Index changed during the read.");
        }

        var document = JsonSerializer.Deserialize<IndexDocument>(data, _options);
        if (document is null || document.Schema != Version || document.ArtifactSha256 != digest)
        {
            throw new InvalidDataException("Index schema or assembly digest mismatch.");
        }

        document.Validate();
        return document;
    }

    public byte[] Encode()
    {
        Validate();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(this, _options);
        return bytes.Length <= MaxBytes ? bytes : throw new InvalidDataException("Index exceeds 4 MiB.");
    }

    private void Validate()
    {
        if (Entries.Length > MaxCases)
        {
            throw new InvalidDataException("Index exceeds the entry limit.");
        }

        var shapes = new HashSet<(string, bool)>();
        var sources = new HashSet<IndexEntry>();
        var count = 0;
        foreach (var entry in Entries)
        {
            if (entry is null || entry.Key.Length is 0 or > MaxKeyLength || entry.Key.Contains('#') || entry.Key.Any(char.IsControl))
            {
                throw new InvalidDataException("Invalid index key.");
            }

            if (entry.Kind == "case")
            {
                // An overload can contribute A[0] alongside a separate A[0]#0.
                if (entry.Repeat is < 0 or > MaxCases || !shapes.Add((entry.Key, entry.Repeat > 0)))
                {
                    throw new InvalidDataException("Duplicate static identity or invalid repeat count.");
                }

                count += Math.Max(1, entry.Repeat);
                if (count > MaxCases)
                {
                    throw new InvalidDataException("Index exceeds the static case limit.");
                }
            }
            else if (entry.Kind is not ("member" or "class" or "combined") || entry.Repeat != 0 || !sources.Add(entry))
            {
                throw new InvalidDataException("Invalid or duplicate dynamic source.");
            }
        }
    }

    public void Query(Stream output, string? uid)
    {
        var known = 0;
        var dynamicCount = 0;
        IndexEntry? match = null;
        foreach (var entry in Entries)
        {
            if (entry.Kind != "case")
            {
                dynamicCount++;
                continue;
            }

            known += Math.Max(1, entry.Repeat);
            if (uid is not null && entry.Matches(uid))
            {
                match = entry;
            }
        }

        using var writer = new Utf8JsonWriter(output);
        writer.WriteStartObject();
        writer.WriteNumber("schema", Version);
        writer.WriteNumber("known", known);
        writer.WriteNumber("dynamic", dynamicCount);
        if (uid is null)
        {
            writer.WritePropertyName("entries");
            JsonSerializer.Serialize(writer, Entries, _options);
        }
        else if (match is null)
        {
            writer.WriteString("resolution", dynamicCount == 0 ? "absent" : "runtimeRequired");
        }
        else
        {
            writer.WriteString("resolution", "known");
            writer.WriteBoolean("explicit", match.Explicit);
            writer.WriteBoolean("skipped", match.Skipped);
        }

        writer.WriteEndObject();
    }
}
