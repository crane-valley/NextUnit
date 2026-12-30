using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpeedComparison.Analysis;

public sealed record HistoryEnvironment
{
    public required string RunnerImage { get; init; }

    public required string RunnerImageVersion { get; init; }

    public required string OperatingSystem { get; init; }

    public required string Architecture { get; init; }

    public required string Processor { get; init; }

    public required int ProcessorCount { get; init; }

    public required string SdkVersion { get; init; }

    public required string RuntimeVersion { get; init; }
}

public sealed record HistoryParticipant
{
    public required string Framework { get; init; }

    public required string Version { get; init; }

    public required double MedianMilliseconds { get; init; }

    public required double NormalizedMedian { get; init; }

    public required RegressionVerdict Verdict { get; init; }

    public required IReadOnlyList<double> SamplesMilliseconds { get; init; }
}

public sealed record HistoryRecord
{
    public const int CurrentSchemaVersion = 1;

    public required int SchemaVersion { get; init; }

    public required DateTimeOffset GeneratedAtUtc { get; init; }

    public required string BenchmarkId { get; init; }

    public required int MetricRevision { get; init; }

    public required string Commit { get; init; }

    public required string Reference { get; init; }

    public required string RunId { get; init; }

    public required string Trigger { get; init; }

    public required int Rounds { get; init; }

    public required int ExpectedTestCount { get; init; }

    public required HistoryEnvironment Environment { get; init; }

    public required IReadOnlyList<HistoryParticipant> Participants { get; init; }
}

public static class PerformanceHistoryStore
{
    public const int MaximumRecords = 100;

    private static readonly JsonSerializerOptions _lineOptions = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    };

    public static IReadOnlyList<HistoryRecord> Read(string path, out int skippedRecords)
    {
        skippedRecords = 0;
        if (!File.Exists(path))
        {
            return [];
        }

        var records = new List<HistoryRecord>();
        foreach (var line in ReadLines(path))
        {
            if (line.Record is null)
            {
                skippedRecords++;
            }
            else
            {
                records.Add(line.Record);
            }
        }

        return records;
    }

    private sealed record StoredLine(string Text, string? BenchmarkId, string? RunId, HistoryRecord? Record);

    private static IEnumerable<StoredLine> ReadLines(string path)
    {
        var seen = new Dictionary<(string Benchmark, string Run), (int Line, HistoryRecord Record)>();
        var number = 0;
        foreach (var text in File.ReadLines(path))
        {
            number++;
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            StoredLine line;
            try
            {
                using var document = JsonDocument.Parse(text);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty(nameof(HistoryRecord.SchemaVersion), out var schema)
                    || schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var version) || version < 1)
                {
                    throw new InvalidDataException("Expected a positive integer SchemaVersion.");
                }

                if (version != HistoryRecord.CurrentSchemaVersion)
                {
                    line = new StoredLine(text, Identifier(root, nameof(HistoryRecord.BenchmarkId)),
                        Identifier(root, nameof(HistoryRecord.RunId)), null);
                }
                else
                {
                    var record = Decode(root);
                    var key = (record.BenchmarkId, record.RunId);
                    if (seen.TryGetValue(key, out var previous))
                    {
                        if (Serialize(previous.Record) != Serialize(record))
                        {
                            throw new InvalidDataException($"Run {record.RunId} conflicts with line {previous.Line}.");
                        }

                        continue;
                    }

                    seen.Add(key, (number, record));
                    line = new StoredLine(text, record.BenchmarkId, record.RunId, record);
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                throw new InvalidDataException($"{path} line {number}: {ex.Message}", ex);
            }

            yield return line;
        }

        static string? Identifier(JsonElement root, string name)
            => root.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;
    }

    public static string Serialize(HistoryRecord record) => JsonSerializer.Serialize(record, _lineOptions);

    public static HistoryRecord Deserialize(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return Decode(document.RootElement);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Invalid history record: {ex.Message}", ex);
        }
    }

    private static HistoryRecord Decode(JsonElement element)
    {
        var record = element.Deserialize<HistoryRecord>(_lineOptions)
            ?? throw new InvalidDataException("The history record deserialised to null.");
        Validate(record, writing: false);
        return record;
    }

    private static void Validate(HistoryRecord record, bool writing)
    {
        if (record.SchemaVersion != HistoryRecord.CurrentSchemaVersion
            || record.MetricRevision <= 0 || record.GeneratedAtUtc == default
            || record.Rounds <= 0 || record.ExpectedTestCount <= 0
            || record.Environment is not { ProcessorCount: > 0 } environment
            || record.Participants is not { Count: > 0 }
            || new[] { record.BenchmarkId, record.RunId, record.Commit, record.Reference, record.Trigger,
                environment.RunnerImage, environment.RunnerImageVersion, environment.OperatingSystem,
                environment.Architecture, environment.Processor, environment.SdkVersion, environment.RuntimeVersion }
                .Any(string.IsNullOrWhiteSpace))
        {
            throw new InvalidDataException("Invalid history schema, run identity, workload or environment.");
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var participant in record.Participants)
        {
            if (participant is null || string.IsNullOrWhiteSpace(participant.Framework)
                || string.IsNullOrWhiteSpace(participant.Version) || !names.Add(participant.Framework)
                || !Enum.IsDefined(participant.Verdict) || participant.SamplesMilliseconds is null)
            {
                throw new InvalidDataException("Invalid or duplicate history participant.");
            }

            // A short or invalid historical series breaks confirmation. Never publish a new one.
            if (writing && (participant.SamplesMilliseconds.Count != record.Rounds
                || participant.SamplesMilliseconds.Any(value => !double.IsFinite(value) || value <= 0)
                || participant.MedianMilliseconds != RobustStatistics.Median(participant.SamplesMilliseconds)
                || !double.IsFinite(participant.NormalizedMedian) || participant.NormalizedMedian < 0))
            {
                throw new InvalidDataException($"Invalid measurements for {participant.Framework}.");
            }
        }

        if (writing && (record.Rounds % names.Count != 0 || !names.Any(RegressionGate.IsGated)))
        {
            throw new InvalidDataException("Expected complete rotations with a NextUnit participant.");
        }
    }

    public static void Append(string path, HistoryRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        Validate(record, writing: true);
        var lines = new List<string>();
        if (File.Exists(path))
        {
            foreach (var line in ReadLines(path))
            {
                if (line.RunId != record.RunId || line.BenchmarkId != record.BenchmarkId)
                {
                    lines.Add(line.Text);
                }
                else if (line.Record is null)
                {
                    throw new InvalidDataException($"Cannot replace run {record.RunId} from an unknown schema.");
                }
            }
        }

        lines.Add(Serialize(record));
        if (lines.Count > MaximumRecords)
        {
            lines.RemoveRange(0, lines.Count - MaximumRecords);
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, Path.GetRandomFileName());
        try
        {
            File.WriteAllLines(temporary, lines);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}

public static class BaselineKey
{
    public static string For(HistoryRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return Compose(
            record.BenchmarkId,
            record.MetricRevision,
            record.ExpectedTestCount,
            record.Rounds,
            ImageKey(record.Environment.RunnerImage, record.Environment.OperatingSystem),
            record.Environment.Architecture,
            record.Environment.SdkVersion,
            record.Environment.RuntimeVersion,
            record.Participants.Select(participant => participant.Framework));
    }

    public static string For(ComparisonResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return Compose(
            result.BenchmarkId,
            result.MetricRevision,
            result.ExpectedTestCount,
            result.Rounds,
            ImageKey(result.RunnerImage, result.OperatingSystem),
            result.Architecture,
            result.DotNetSdkVersion,
            result.Runtime,
            result.Summaries.Select(summary => summary.Framework));
    }

    private static string ImageKey(string image, string operatingSystem)
    {
        if (image != "local")
        {
            return image;
        }

        return $"local ({operatingSystem})";
    }

    private static string Compose(
        string benchmarkId,
        int metricRevision,
        int expectedTestCount,
        int rounds,
        string runnerImage,
        string architecture,
        string sdkVersion,
        string runtimeVersion,
        IEnumerable<string> frameworks)
    {
        // The references normalize the metric, so another set of them makes older runs incomparable.
        var references = frameworks
            .Where(framework => !RegressionGate.IsGated(framework))
            .Order(StringComparer.Ordinal);
        return string.Join(
            " | ",
            benchmarkId,
            // A changed measurement need not change any count, so the revision is part of the key.
            FormattableString.Invariant($"metric r{metricRevision}"),
            FormattableString.Invariant($"{expectedTestCount} tests"),
            // Fewer rounds are too few samples for the rank test, so such runs form their own series.
            FormattableString.Invariant($"{rounds} rounds"),
            runnerImage,
            architecture,
            $"sdk {MajorMinor(sdkVersion)}",
            $"runtime {MajorMinor(runtimeVersion)}",
            $"references {string.Join(", ", references)}");
    }

    // Hosted runners change patches almost every week, which would reset the baseline each time.
    private static string MajorMinor(string version)
    {
        var start = version.AsSpan().IndexOfAnyInRange('0', '9');
        if (start < 0)
        {
            return version;
        }

        var end = start;
        var separatorSeen = false;
        while (end < version.Length)
        {
            var character = version[end];
            if (char.IsAsciiDigit(character))
            {
                end++;
            }
            else if (character == '.' && !separatorSeen && end + 1 < version.Length && char.IsAsciiDigit(version[end + 1]))
            {
                separatorSeen = true;
                end++;
            }
            else
            {
                break;
            }
        }

        return version[start..end];
    }
}
