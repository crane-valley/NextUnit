namespace SpeedComparison.Analysis;

public enum RegressionVerdict
{
    NotEvaluated,

    InsufficientBaseline,

    Stable,

    Improved,

    Suspected,

    Confirmed
}

public enum GateSeries
{
    Baseline,

    PullRequest
}

public sealed record ParticipantAssessment
{
    public required string Framework { get; init; }

    public required RegressionVerdict Verdict { get; init; }

    public required int CurrentSampleCount { get; init; }

    public required double CurrentNormalizedMedian { get; init; }

    public required double BaselineNormalizedMedian { get; init; }

    public required double RelativeChange { get; init; }

    public required double BaselineRobustDeviation { get; init; }

    public required double RegressionProbability { get; init; }

    public required double ImprovementProbability { get; init; }

    public required int BaselineRunCount { get; init; }

    public required RegressionVerdict PreviousVerdict { get; init; }
}

public sealed record GateResult
{
    public required string BaselineKey { get; init; }

    public required GateSeries Series { get; init; }

    public required int BaselineRunCount { get; init; }

    public required int SkippedRecordCount { get; init; }

    public required IReadOnlyList<string> ReferenceVersionChanges { get; init; }

    public required IReadOnlyList<ParticipantAssessment> Assessments { get; init; }

    public required IReadOnlyList<ParticipantAssessment> CrossModeAssessments { get; init; }

    public required HistoryRecord Record { get; init; }

    public bool HasConfirmedRegression
        => Assessments.Any(assessment => assessment.Verdict == RegressionVerdict.Confirmed);
}

public static class RegressionGate
{
    public const int BaselineWindow = 20;

    // Two runs cannot show a spread.
    public const int MinimumBaselineRuns = 3;

    // Stricter than 0.05, because the samples pooled within a run are correlated and flatter the rank test.
    public const double SignificanceLevel = 0.01;

    public const double MinimumRelativeChange = 0.05;

    public const double RobustDeviationMultiple = 3.0;

    public const int MinimumComparableSamples = 8;

    public static bool IsGated(string framework)
        => framework.StartsWith("NextUnit", StringComparison.Ordinal);

    public static GateResult Evaluate(
        ComparisonResult result,
        IReadOnlyList<HistoryRecord> history,
        GateSeries series,
        int skippedRecordCount = 0)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(history);
        if (result.MetricRevision != ComparisonResult.CurrentMetricRevision)
        {
            throw new ArgumentException(
                $"Result metric revision {result.MetricRevision} is not supported by this analyzer "
                + $"(revision {ComparisonResult.CurrentMetricRevision}). Rerun the comparison before analyzing it.",
                nameof(result));
        }

        ValidateMeasurements(result);
        var key = BaselineKey.For(result);
        var currentSamples = SamplesByFramework(result);
        var references = result.Summaries.Select(summary => summary.Framework)
            .Where(framework => !IsGated(framework)).Order(StringComparer.Ordinal).ToArray();
        var normalized = Normalize(currentSamples, references, result.Rounds);
        var crossModeNormalized = Normalize(currentSamples, references, result.Rounds, false);

        var baseline = history
            .Where(record => record.GeneratedAtUtc < result.GeneratedAtUtc && record.RunId != result.RunId)
            .DistinctBy(record => (record.BenchmarkId, record.RunId))
            .Where(record => string.Equals(BaselineKey.For(record), key, StringComparison.Ordinal))
            .OrderBy(record => record.GeneratedAtUtc)
            .TakeLast(BaselineWindow)
            .ToArray();

        var assessments = new List<ParticipantAssessment>();
        foreach (var summary in result.Summaries.Where(summary => IsGated(summary.Framework)))
        {
            assessments.Add(Assess(summary.Framework, normalized, baseline, series));
        }

        return new GateResult
        {
            BaselineKey = key,
            Series = series,
            BaselineRunCount = baseline.Length,
            SkippedRecordCount = skippedRecordCount,
            ReferenceVersionChanges = ReferenceVersionChanges(result, baseline),
            Assessments = assessments,
            // History stores only the same-mode verdict, so a cross-mode one can never be confirmed.
            CrossModeAssessments = result.Summaries.Where(summary => IsGated(summary.Framework))
                .Select(summary => Assess(summary.Framework, crossModeNormalized,
                    baseline, GateSeries.PullRequest, false)).ToArray(),
            Record = BuildRecord(result, currentSamples, normalized, assessments)
        };
    }

    // Not part of the baseline key: reference versions move too often for a baseline ever to arm.
    private static IReadOnlyList<string> ReferenceVersionChanges(
        ComparisonResult result,
        IReadOnlyList<HistoryRecord> baseline)
    {
        if (baseline.Count == 0)
        {
            return [];
        }

        var previous = baseline[^1].Participants.ToDictionary(
            participant => participant.Framework,
            participant => participant.Version,
            StringComparer.Ordinal);

        return result.Summaries
            .Where(summary => !IsGated(summary.Framework))
            .Where(summary => previous.TryGetValue(summary.Framework, out var version)
                && !string.Equals(version, summary.Version, StringComparison.Ordinal))
            .Select(summary => $"{summary.Framework} {previous[summary.Framework]} -> {summary.Version}")
            .ToArray();
    }

    private static ParticipantAssessment Assess(
        string framework,
        IReadOnlyDictionary<string, double[]> normalized,
        IReadOnlyList<HistoryRecord> baseline,
        GateSeries series,
        bool matchExecutionMode = true)
    {
        var current = normalized.TryGetValue(framework, out var samples) ? samples : [];
        var currentMedian = current.Length > 0 ? RobustStatistics.Median(current) : 0;

        // The floor uses run medians, which are independent. The rank test needs the samples inside the runs.
        var usable = new List<double[]>();
        var previousVerdict = RegressionVerdict.NotEvaluated;
        for (var index = 0; index < baseline.Count; index++)
        {
            var record = baseline[index];
            var normalizedRecord = NormalizeRecord(record, matchExecutionMode);
            if (!normalizedRecord.TryGetValue(framework, out var values)
                || values.Length < MinimumComparableSamples)
            {
                continue;
            }

            usable.Add(values);
            // A missing or unusable predecessor breaks confirmation even if an older usable run regressed.
            if (matchExecutionMode && index == baseline.Count - 1)
            {
                previousVerdict = record.Participants.First(participant => participant.Framework == framework).Verdict;
            }
        }

        if (usable.Count < MinimumBaselineRuns || current.Length < MinimumComparableSamples)
        {
            return new ParticipantAssessment
            {
                Framework = framework,
                Verdict = RegressionVerdict.InsufficientBaseline,
                CurrentSampleCount = current.Length,
                CurrentNormalizedMedian = currentMedian,
                BaselineNormalizedMedian = 0,
                RelativeChange = 0,
                BaselineRobustDeviation = 0,
                RegressionProbability = 1,
                ImprovementProbability = 1,
                BaselineRunCount = usable.Count,
                PreviousVerdict = previousVerdict
            };
        }

        var runMedians = usable.Select(RobustStatistics.Median).ToArray();
        var pooled = usable.SelectMany(values => values).ToArray();
        var baselineMedian = RobustStatistics.Median(runMedians);
        var robustDeviation = RobustStatistics.RobustStandardDeviation(runMedians);
        var relativeChange = (currentMedian - baselineMedian) / baselineMedian;
        var regressionProbability = RobustStatistics.UpperTailProbability(current, pooled);
        var improvementProbability = RobustStatistics.UpperTailProbability(pooled, current);
        var floor = RobustDeviationMultiple * robustDeviation;

        var verdict = RegressionVerdict.Stable;
        if (relativeChange >= MinimumRelativeChange
            && currentMedian - baselineMedian >= floor
            && regressionProbability < SignificanceLevel)
        {
            // A pull request never enters the history, so the run before it says nothing about this change.
            verdict = series == GateSeries.Baseline
                && previousVerdict is RegressionVerdict.Suspected or RegressionVerdict.Confirmed
                    ? RegressionVerdict.Confirmed
                    : RegressionVerdict.Suspected;
        }
        else if (relativeChange <= -MinimumRelativeChange
            && baselineMedian - currentMedian >= floor
            && improvementProbability < SignificanceLevel)
        {
            verdict = RegressionVerdict.Improved;
        }

        return new ParticipantAssessment
        {
            Framework = framework,
            Verdict = verdict,
            CurrentSampleCount = current.Length,
            CurrentNormalizedMedian = currentMedian,
            BaselineNormalizedMedian = baselineMedian,
            RelativeChange = relativeChange,
            BaselineRobustDeviation = robustDeviation,
            RegressionProbability = regressionProbability,
            ImprovementProbability = improvementProbability,
            BaselineRunCount = runMedians.Length,
            PreviousVerdict = previousVerdict
        };
    }

    private static HistoryRecord BuildRecord(
        ComparisonResult result,
        IReadOnlyDictionary<string, double[]> samples,
        IReadOnlyDictionary<string, double[]> normalized,
        IReadOnlyList<ParticipantAssessment> assessments)
    {
        var participants = result.Summaries.Select(summary => new HistoryParticipant
        {
            Framework = summary.Framework,
            Version = summary.Version,
            MedianMilliseconds = RobustStatistics.Median(samples[summary.Framework]),
            NormalizedMedian = normalized.TryGetValue(summary.Framework, out var values) && values.Length > 0
                ? RobustStatistics.Median(values)
                : 0,
            Verdict = assessments.FirstOrDefault(assessment => assessment.Framework == summary.Framework)?.Verdict
                ?? RegressionVerdict.NotEvaluated,
            SamplesMilliseconds = samples[summary.Framework]
        }).ToArray();

        return new HistoryRecord
        {
            SchemaVersion = HistoryRecord.CurrentSchemaVersion,
            GeneratedAtUtc = result.GeneratedAtUtc,
            BenchmarkId = result.BenchmarkId,
            MetricRevision = result.MetricRevision,
            Commit = result.Commit,
            Reference = result.Reference,
            RunId = result.RunId,
            Trigger = result.Trigger,
            Rounds = result.Rounds,
            ExpectedTestCount = result.ExpectedTestCount,
            Environment = new HistoryEnvironment
            {
                RunnerImage = result.RunnerImage,
                RunnerImageVersion = result.RunnerImageVersion,
                OperatingSystem = result.OperatingSystem,
                Architecture = result.Architecture,
                Processor = result.Processor,
                ProcessorCount = result.ProcessorCount,
                SdkVersion = result.DotNetSdkVersion,
                RuntimeVersion = result.Runtime
            },
            Participants = participants
        };
    }

    private static void ValidateMeasurements(ComparisonResult result)
    {
        if (result.BenchmarkId != ComparisonResult.RoundRobinBenchmarkId || result.GeneratedAtUtc == default
            || result.ExpectedTestCount <= 0 || result.ProcessorCount <= 0
            || new[] { result.RunId, result.Commit, result.Reference, result.Trigger, result.RunnerImage,
                result.RunnerImageVersion, result.OperatingSystem, result.Architecture, result.Processor,
                result.DotNetSdkVersion, result.Runtime, result.Methodology }.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("Invalid run identity, workload or environment.", nameof(result));
        }

        if (result.Rounds <= 0 || result.Summaries is not { Count: > 0 } || result.Measurements is null
            || result.Rounds % result.Summaries.Count != 0
            || result.Measurements.Count != (long)result.Rounds * result.Summaries.Count
            || !result.Summaries.Any(s => s is not null && !string.IsNullOrWhiteSpace(s.Framework) && IsGated(s.Framework)))
        {
            throw new ArgumentException("Expected a complete measurement grid with a NextUnit participant.", nameof(result));
        }

        var frameworks = new HashSet<string>(StringComparer.Ordinal);
        foreach (var summary in result.Summaries)
        {
            if (summary is null || string.IsNullOrWhiteSpace(summary.Framework)
                || string.IsNullOrWhiteSpace(summary.Version) || !frameworks.Add(summary.Framework) || summary.Runs != result.Rounds)
            {
                throw new ArgumentException("Invalid or duplicate participant summary.", nameof(result));
            }
        }

        var positionCounts = new Dictionary<(string Framework, int Position), int>();
        var rotations = result.Rounds / frameworks.Count;
        var positions = new HashSet<(int Round, int Position)>();
        var samples = new HashSet<(int Round, string Framework)>();
        foreach (var sample in result.Measurements)
        {
            if (sample is null || !frameworks.Contains(sample.Framework)
                || sample.Round < 1 || sample.Round > result.Rounds
                || sample.Position < 1 || sample.Position > frameworks.Count
                || !double.IsFinite(sample.ElapsedMilliseconds) || sample.ElapsedMilliseconds <= 0
                || !positions.Add((sample.Round, sample.Position)) || !samples.Add((sample.Round, sample.Framework)))
            {
                throw new ArgumentException($"Invalid or duplicate measurement: {sample}", nameof(result));
            }

            var slot = (sample.Framework, sample.Position);
            var count = positionCounts.GetValueOrDefault(slot) + 1;
            if (count > rotations)
            {
                throw new ArgumentException($"Uneven run positions for {sample.Framework}.", nameof(result));
            }

            positionCounts[slot] = count;
        }
    }

    private static Dictionary<string, double[]> SamplesByFramework(ComparisonResult result)
        => result.Measurements
            .GroupBy(measurement => measurement.Framework, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.OrderBy(measurement => measurement.Round).Select(measurement => measurement.ElapsedMilliseconds).ToArray(),
                StringComparer.Ordinal);

    private static Dictionary<string, double[]> NormalizeRecord(HistoryRecord record, bool matchExecutionMode)
    {
        var samples = record.Participants.ToDictionary(
            participant => participant.Framework,
            participant => participant.SamplesMilliseconds.ToArray(),
            StringComparer.Ordinal);
        var references = samples.Keys.Where(framework => !IsGated(framework)).Order(StringComparer.Ordinal).ToArray();
        return Normalize(samples, references, record.Rounds, matchExecutionMode);
    }

    public static bool IsAot(string framework) => framework.EndsWith(" (AOT)", StringComparison.Ordinal);

    // Another startup model would distort the ratio, so a missing same-mode reference means no evaluation.
    private static Dictionary<string, double[]> Normalize(
        IReadOnlyDictionary<string, double[]> samples,
        IReadOnlyList<string> references,
        int rounds,
        bool matchExecutionMode = true)
    {
        var normalized = new Dictionary<string, double[]>(StringComparer.Ordinal);
        foreach (var (framework, values) in samples)
        {
            var peers = references.Where(reference =>
                !matchExecutionMode || IsAot(reference) == IsAot(framework)).ToArray();
            if (peers.Length == 0 || values.Length != rounds
                || peers.Any(peer => !samples.TryGetValue(peer, out var series) || series.Length != rounds))
            {
                continue;
            }

            var series = new double[rounds];
            var buffer = new double[peers.Length];
            var valid = true;
            for (var round = 0; round < rounds; round++)
            {
                for (var index = 0; index < peers.Length; index++)
                {
                    buffer[index] = samples[peers[index]][round];
                }

                if (Array.Exists(buffer, value => !double.IsFinite(value) || value <= 0)
                    || !double.IsFinite(values[round]) || values[round] <= 0)
                {
                    valid = false;
                    break;
                }

                series[round] = values[round] / RobustStatistics.GeometricMean(buffer);
                if (!double.IsFinite(series[round]) || series[round] <= 0)
                {
                    valid = false;
                    break;
                }
            }

            if (valid)
            {
                normalized[framework] = series;
            }
        }

        return normalized;
    }
}
