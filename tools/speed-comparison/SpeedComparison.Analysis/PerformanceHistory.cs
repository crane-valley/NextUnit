using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpeedComparison.Analysis;

/// <summary>The environment a run was measured in. Everything here is recorded; only part of it keys the baseline.</summary>
public sealed record HistoryEnvironment
{
    /// <summary>The hosted runner image family, for example <c>ubuntu24</c>.</summary>
    public required string RunnerImage { get; init; }

    /// <summary>The exact hosted runner image build.</summary>
    public required string RunnerImageVersion { get; init; }

    /// <summary>The operating system description reported by the runtime.</summary>
    public required string OperatingSystem { get; init; }

    /// <summary>The process architecture.</summary>
    public required string Architecture { get; init; }

    /// <summary>The processor identifier, where the platform exposes one.</summary>
    public required string Processor { get; init; }

    /// <summary>The number of logical processors.</summary>
    public required int ProcessorCount { get; init; }

    /// <summary>The .NET SDK version that built the participants.</summary>
    public required string SdkVersion { get; init; }

    /// <summary>The runtime description the participants executed on.</summary>
    public required string RuntimeVersion { get; init; }
}

/// <summary>One participant of a recorded run, with the raw samples needed to re-analyse it later.</summary>
public sealed record HistoryParticipant
{
    /// <summary>The participant name, for example <c>NextUnit (AOT)</c>.</summary>
    public required string Framework { get; init; }

    /// <summary>The participant's framework version.</summary>
    public required string Version { get; init; }

    /// <summary>The median wall-clock time of the participant in this run.</summary>
    public required double MedianMilliseconds { get; init; }

    /// <summary>The median of the per-round reference-normalised samples in this run.</summary>
    public required double NormalizedMedian { get; init; }

    /// <summary>The verdict this run reached for the participant, which later runs read to require a repeat.</summary>
    public required RegressionVerdict Verdict { get; init; }

    /// <summary>Wall-clock samples in round order, so index <c>i</c> is round <c>i + 1</c> for every participant.</summary>
    public required IReadOnlyList<double> SamplesMilliseconds { get; init; }
}

/// <summary>One appended line of the rolling performance history.</summary>
public sealed record HistoryRecord
{
    /// <summary>The schema readers accept; a reader skips any other version instead of failing the gate.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>The schema this record was written with.</summary>
    public required int SchemaVersion { get; init; }

    /// <summary>When the run finished.</summary>
    public required DateTimeOffset GeneratedAtUtc { get; init; }

    /// <summary>The measured workload identifier.</summary>
    public required string BenchmarkId { get; init; }

    /// <summary>The metric revision the run was measured under.</summary>
    public required int MetricRevision { get; init; }

    /// <summary>The commit the measured executables were built from.</summary>
    public required string Commit { get; init; }

    /// <summary>The git reference the run was triggered on.</summary>
    public required string Reference { get; init; }

    /// <summary>The CI run identifier.</summary>
    public required string RunId { get; init; }

    /// <summary>What started the run.</summary>
    public required string Trigger { get; init; }

    /// <summary>Measured rounds per participant.</summary>
    public required int Rounds { get; init; }

    /// <summary>The number of tests every participant reported.</summary>
    public required int ExpectedTestCount { get; init; }

    /// <summary>The environment the run was measured in.</summary>
    public required HistoryEnvironment Environment { get; init; }

    /// <summary>Every participant of the run.</summary>
    public required IReadOnlyList<HistoryParticipant> Participants { get; init; }
}

/// <summary>
/// Reads and appends the rolling history. The store is a JSON Lines file so appending is a single line,
/// a corrupted line is isolated to one run, and a reviewer can diff two runs without a tool.
/// </summary>
public static class PerformanceHistoryStore
{
    /// <summary>
    /// The number of runs the file keeps. At the weekly cadence this is roughly two years, and it stays
    /// far above the baseline window even if a second runner image is added later.
    /// </summary>
    public const int MaximumRecords = 100;

    /// <summary>Serialisation is deliberately compact so one record occupies exactly one line.</summary>
    private static readonly JsonSerializerOptions _lineOptions = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>Reads every record the current schema understands, oldest first.</summary>
    /// <param name="path">The JSON Lines file. A missing file reads as an empty history.</param>
    /// <param name="skippedRecords">The number of lines written by another schema version.</param>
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

    /// <summary>Serialises one record as the single line the store appends.</summary>
    public static string Serialize(HistoryRecord record) => JsonSerializer.Serialize(record, _lineOptions);

    /// <summary>Deserialises a record written by <see cref="Serialize"/>.</summary>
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

    /// <summary>
    /// Appends <paramref name="record"/> and trims the file to the most recent <see cref="MaximumRecords"/>
    /// lines. Trimming keeps the store bounded without needing a retention job.
    /// <para>
    /// The append replaces any record already stored for the same run and benchmark rather than adding a
    /// second copy. A publishing job that retries after an uncertain push would otherwise record the same
    /// run twice, and the baseline would count one measurement as two independent observations.
    /// </para>
    /// </summary>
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

/// <summary>Computes the key that decides which recorded runs a candidate run may be compared against.</summary>
public static class BaselineKey
{
    /// <summary>Builds the key from a recorded run.</summary>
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

    /// <summary>Builds the key from a freshly measured run.</summary>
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

        // Local archives lack a hosted image family. Keep different systems separate even on the same CPU.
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
        // Only participants that are not gated enter the key. They form the reference the metric is
        // normalised against, so changing that set changes what the numbers mean; the gated participants
        // are expected to come and go with the product and must not split the baseline.
        var references = frameworks
            .Where(framework => !RegressionGate.IsGated(framework))
            .Order(StringComparer.Ordinal);
        return string.Join(
            " | ",
            benchmarkId,
            // How a run is measured is not derivable from any count: changing the warm-up policy, the
            // process arguments, the normalisation, or which tests make up the suite all leave every other
            // element identical. The revision is bumped by hand to retire the baseline in those cases.
            FormattableString.Invariant($"metric r{metricRevision}"),
            // Resizing the suite changes the mix of startup, scheduling, and execution the ratio measures,
            // so runs of a differently sized workload are not comparable however stable the machine was.
            FormattableString.Invariant($"{expectedTestCount} tests"),
            // A dispatch may legally ask for fewer rounds than the schedule uses. Those runs carry too few
            // samples for the rank test to decide anything, so they must form their own series rather than
            // land in the normal one as an unearned Stable and displace a suspected run from the chain.
            FormattableString.Invariant($"{rounds} rounds"),
            runnerImage,
            architecture,
            $"sdk {MajorMinor(sdkVersion)}",
            $"runtime {MajorMinor(runtimeVersion)}",
            $"references {string.Join(", ", references)}");
    }

    /// <summary>
    /// Reduces a version to major.minor. Patch-level churn on a hosted runner would otherwise reset the
    /// baseline almost every week, and same-mode normalisation reduces common movement. It does not guarantee that a patch affects
    /// every participant equally; exact versions remain recorded for diagnosis.
    /// </summary>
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
