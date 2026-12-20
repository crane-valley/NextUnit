using NextUnit;

namespace SpeedComparison.Analysis.Tests;

/// <summary>Covers the decisions the gate is allowed to reach, and the ones it must refuse to reach.</summary>
public class RegressionGateTests
{
    [Test]
    public void InvalidMeasurements_CannotBecomeHistory()
    {
        var result = SyntheticRuns.Result(SyntheticRuns.Samples(1));
        var first = result.Measurements[0];
        void Reject(ComparisonResult invalid) =>
            Assert.Throws<ArgumentException>(() => RegressionGate.Evaluate(invalid, [], GateSeries.Baseline));

        Reject(result with { Measurements = [] });
        Reject(result with { Summaries = [.. result.Summaries, result.Summaries[0]] });
        foreach (var sample in new[]
        {
            first with { Round = 0 },
            first with { Round = 2, Position = 2 },
            first with { Position = 2 },
            first with { Framework = result.Summaries[1].Framework },
            first with { ElapsedMilliseconds = -1 }
        })
        {
            Reject(result with { Measurements = [sample, .. result.Measurements.Skip(1)] });
        }
    }

    [Test]
    public void EmptyHistory_LeavesTheGateDisarmed()
    {
        var result = RegressionGate.Evaluate(SyntheticRuns.Result(SyntheticRuns.Samples(seed: 100)), [], GateSeries.Baseline);

        Assert.Equal(RegressionVerdict.InsufficientBaseline, Subject(result).Verdict);
        Assert.False(result.HasConfirmedRegression);
    }

    [Test]
    public void FewerRunsThanTheMinimum_LeavesTheGateDisarmed()
    {
        var history = SyntheticRuns.Baseline(RegressionGate.MinimumBaselineRuns - 1);
        var regressed = SyntheticRuns.Samples(seed: 100, subjectMilliseconds: 400.0);

        var result = RegressionGate.Evaluate(SyntheticRuns.Result(regressed), history, GateSeries.Baseline);

        Assert.Equal(RegressionVerdict.InsufficientBaseline, Subject(result).Verdict);
    }

    [Test]
    public void UnchangedRun_IsStable()
    {
        var history = SyntheticRuns.Baseline(10);

        var result = RegressionGate.Evaluate(
            SyntheticRuns.Result(SyntheticRuns.Samples(seed: 100)),
            history,
            GateSeries.Baseline);

        Assert.Equal(RegressionVerdict.Stable, Subject(result).Verdict);
    }

    [Test]
    public void SlowerMachine_IsStable()
    {
        // Every participant runs in the same round on the same machine, so a runner that is 40 percent
        // slower must cancel out entirely. This is the property the whole gate rests on.
        var history = SyntheticRuns.Baseline(10);
        var slowMachine = SyntheticRuns.Samples(seed: 100, machineFactor: 1.4);

        var result = RegressionGate.Evaluate(SyntheticRuns.Result(slowMachine), history, GateSeries.Baseline);

        Assert.Equal(RegressionVerdict.Stable, Subject(result).Verdict);
    }

    [Test]
    public void ChangeBelowTheEffectThreshold_IsStable()
    {
        var history = SyntheticRuns.Baseline(10);
        var slightlySlower = SyntheticRuns.Samples(seed: 100, subjectMilliseconds: 300.0 * 1.02);

        var result = RegressionGate.Evaluate(SyntheticRuns.Result(slightlySlower), history, GateSeries.Baseline);

        Assert.Equal(RegressionVerdict.Stable, Subject(result).Verdict);
    }

    [Test]
    public void FirstRegressedRun_IsSuspectedRatherThanFailing()
    {
        var history = SyntheticRuns.Baseline(10);
        var regressed = SyntheticRuns.Samples(seed: 100, subjectMilliseconds: 300.0 * 1.25);

        var result = RegressionGate.Evaluate(SyntheticRuns.Result(regressed), history, GateSeries.Baseline);

        Assert.Equal(RegressionVerdict.Suspected, Subject(result).Verdict);
        Assert.False(result.HasConfirmedRegression);
    }

    [Test]
    public void RepeatedRegression_IsConfirmed()
    {
        var history = SyntheticRuns.Baseline(10);
        history[^1] = SyntheticRuns.Record(
            SyntheticRuns.Samples(seed: 50, subjectMilliseconds: 300.0 * 1.25),
            runId: "baseline-suspected",
            generatedAtUtc: new DateTimeOffset(2026, 3, 20, 0, 0, 0, TimeSpan.Zero),
            verdict: RegressionVerdict.Suspected);
        var regressed = SyntheticRuns.Samples(seed: 100, subjectMilliseconds: 300.0 * 1.25);

        var result = RegressionGate.Evaluate(SyntheticRuns.Result(regressed), history, GateSeries.Baseline);

        Assert.Equal(RegressionVerdict.Confirmed, Subject(result).Verdict);
        Assert.True(result.HasConfirmedRegression);
    }

    [Test]
    public void PullRequestSeries_NeverConfirms()
    {
        // A pull-request run does not enter the history, so the run before it belongs to the default
        // branch and cannot corroborate anything about the change under review.
        var history = SyntheticRuns.Baseline(10);
        history[^1] = SyntheticRuns.Record(
            SyntheticRuns.Samples(seed: 50, subjectMilliseconds: 300.0 * 1.25),
            runId: "baseline-suspected",
            generatedAtUtc: new DateTimeOffset(2026, 3, 20, 0, 0, 0, TimeSpan.Zero),
            verdict: RegressionVerdict.Suspected);
        var regressed = SyntheticRuns.Samples(seed: 100, subjectMilliseconds: 300.0 * 1.25);

        var result = RegressionGate.Evaluate(SyntheticRuns.Result(regressed), history, GateSeries.PullRequest);

        Assert.Equal(RegressionVerdict.Suspected, Subject(result).Verdict);
        Assert.False(result.HasConfirmedRegression);
    }

    [Test]
    public void FasterRun_IsReportedAsAnImprovement()
    {
        var history = SyntheticRuns.Baseline(10);
        var faster = SyntheticRuns.Samples(seed: 100, subjectMilliseconds: 300.0 * 0.8);

        var result = RegressionGate.Evaluate(SyntheticRuns.Result(faster), history, GateSeries.Baseline);

        Assert.Equal(RegressionVerdict.Improved, Subject(result).Verdict);
        Assert.False(result.HasConfirmedRegression);
    }

    [Test]
    public void RecordedRunsFromAnotherEnvironment_AreNotComparable()
    {
        var history = SyntheticRuns.Baseline(10)
            .Select(record => record with
            {
                Environment = record.Environment with { RunnerImage = "windows2025" }
            })
            .ToList();

        var result = RegressionGate.Evaluate(
            SyntheticRuns.Result(SyntheticRuns.Samples(seed: 100)),
            history,
            GateSeries.Baseline);

        Assert.Equal(0, result.BaselineRunCount);
        Assert.Equal(RegressionVerdict.InsufficientBaseline, Subject(result).Verdict);
    }

    [Test]
    public void BaselineIsLimitedToTheConfiguredWindow()
    {
        var history = SyntheticRuns.Baseline(RegressionGate.BaselineWindow + 15);

        var result = RegressionGate.Evaluate(
            SyntheticRuns.Result(SyntheticRuns.Samples(seed: 100)),
            history,
            GateSeries.Baseline);

        Assert.Equal(RegressionGate.BaselineWindow, result.BaselineRunCount);
    }

    [Test]
    public void TheRunItselfIsNeverPartOfItsOwnBaseline()
    {
        var history = SyntheticRuns.Baseline(10);
        history.Add(SyntheticRuns.Record(
            SyntheticRuns.Samples(seed: 100),
            runId: "current",
            generatedAtUtc: new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero)));

        var result = RegressionGate.Evaluate(
            SyntheticRuns.Result(SyntheticRuns.Samples(seed: 100), runId: "current"),
            history,
            GateSeries.Baseline);

        Assert.Equal(10, result.BaselineRunCount);
    }

    [Test]
    public void TheProducedRecordCarriesTheVerdictAndTheRawSamples()
    {
        var history = SyntheticRuns.Baseline(10);
        var samples = SyntheticRuns.Samples(seed: 100, subjectMilliseconds: 300.0 * 1.25);

        var result = RegressionGate.Evaluate(SyntheticRuns.Result(samples), history, GateSeries.Baseline);

        var subject = result.Record.Participants.Single(participant => participant.Framework == SyntheticRuns.Subject);
        Assert.Equal(RegressionVerdict.Suspected, subject.Verdict);
        Assert.Equal(samples[SyntheticRuns.Subject].Length, subject.SamplesMilliseconds.Count);
        var reference = result.Record.Participants.Single(participant => participant.Framework == "TUnit");
        Assert.Equal(RegressionVerdict.NotEvaluated, reference.Verdict);
    }

    [Test]
    public void ARunThatDidNotMeasureTheParticipantCannotCorroborate()
    {
        // Gated participants are deliberately not part of the baseline key, so one can be dropped and later
        // restored. A suspected verdict from before the gap must not confirm a repeat that never happened.
        var history = SyntheticRuns.Baseline(10);
        history[^2] = SyntheticRuns.Record(
            SyntheticRuns.Samples(seed: 50, subjectMilliseconds: 300.0 * 1.25),
            runId: "baseline-suspected",
            // Dated before the final record so the run without the participant stays the most recent one.
            generatedAtUtc: new DateTimeOffset(2026, 2, 26, 0, 0, 0, TimeSpan.Zero),
            verdict: RegressionVerdict.Suspected);
        history[^1] = WithoutSubject(history[^1]);
        var regressed = SyntheticRuns.Samples(seed: 100, subjectMilliseconds: 300.0 * 1.25);

        var result = RegressionGate.Evaluate(SyntheticRuns.Result(regressed), history, GateSeries.Baseline);

        Assert.Equal(RegressionVerdict.Suspected, Subject(result).Verdict);
        Assert.False(result.HasConfirmedRegression);
    }

    [Test]
    public void ARunThatDidNotMeasureTheParticipantStillFeedsTheStatistics()
    {
        var history = SyntheticRuns.Baseline(10);
        history[^1] = WithoutSubject(history[^1]);

        var result = RegressionGate.Evaluate(
            SyntheticRuns.Result(SyntheticRuns.Samples(seed: 100)),
            history,
            GateSeries.Baseline);

        Assert.Equal(10, result.BaselineRunCount);
        Assert.Equal(9, Subject(result).BaselineRunCount);
        Assert.Equal(RegressionVerdict.Stable, Subject(result).Verdict);
    }

    [Test]
    public void ARecordCarryingANonPositiveSampleIsDropped()
    {
        // The history is a git branch, so a hand-edited or truncated record can carry a sample no
        // measurement would produce. It must not reach the statistics, where it would poison the divisor.
        var history = SyntheticRuns.Baseline(10);
        history[^1] = WithSubjectSamples(history[^1], [0.0, 0.0, 0.0]);

        var result = RegressionGate.Evaluate(
            SyntheticRuns.Result(SyntheticRuns.Samples(seed: 100)),
            history,
            GateSeries.Baseline);

        Assert.Equal(9, Subject(result).BaselineRunCount);
        Assert.Equal(RegressionVerdict.Stable, Subject(result).Verdict);
    }

    [Test]
    public void ABaselineOfOnlyCorruptRecordsLeavesTheGateDisarmed()
    {
        var history = SyntheticRuns.Baseline(10)
            .Select(record => WithSubjectSamples(record, [0.0, 0.0, 0.0]))
            .ToList();

        var result = RegressionGate.Evaluate(
            SyntheticRuns.Result(SyntheticRuns.Samples(seed: 100, subjectMilliseconds: 300.0 * 1.25)),
            history,
            GateSeries.Baseline);

        Assert.Equal(RegressionVerdict.InsufficientBaseline, Subject(result).Verdict);
        Assert.Equal(0, Subject(result).RelativeChange, 1e-12);
        Assert.False(result.HasConfirmedRegression);
    }

    [Test]
    public void AReferenceFrameworkUpgradeIsNamedInTheResult()
    {
        var history = SyntheticRuns.Baseline(10);
        var upgraded = SyntheticRuns.Result(SyntheticRuns.Samples(seed: 100));
        upgraded = upgraded with
        {
            Summaries = [.. upgraded.Summaries.Select(summary =>
                summary.Framework == "TUnit" ? summary with { Version = "2.0.0" } : summary)]
        };

        var result = RegressionGate.Evaluate(upgraded, history, GateSeries.Baseline);

        Assert.Equal(1, result.ReferenceVersionChanges.Count);
        Assert.Contains("TUnit 1.0.0 -> 2.0.0", result.ReferenceVersionChanges[0]);
    }

    [Test]
    public void UnchangedReferenceFrameworksAreNotReported()
    {
        var history = SyntheticRuns.Baseline(10);

        var result = RegressionGate.Evaluate(
            SyntheticRuns.Result(SyntheticRuns.Samples(seed: 100)),
            history,
            GateSeries.Baseline);

        Assert.Equal(0, result.ReferenceVersionChanges.Count);
    }

    [Test]
    public void OnlyThisProjectsParticipantsAreGated()
    {
        Assert.True(RegressionGate.IsGated("NextUnit"));
        Assert.True(RegressionGate.IsGated("NextUnit (AOT)"));
        Assert.False(RegressionGate.IsGated("TUnit"));
        Assert.False(RegressionGate.IsGated("xUnit"));
    }

    [Test]
    public void OnlyDistinctEarlierRunsCanConfirmARegression()
    {
        var current = SyntheticRuns.Result(SyntheticRuns.Samples(100, subjectMilliseconds: 400));
        var history = SyntheticRuns.Baseline(3);
        var duplicate = RegressionGate.Evaluate(current, [history[0], history[0], history[0]], GateSeries.Baseline);
        Assert.Equal(1, duplicate.BaselineRunCount);
        Assert.Equal(RegressionVerdict.InsufficientBaseline, Subject(duplicate).Verdict);

        foreach (var offset in new[] { 0, 1 })
        {
            var other = history[0] with
            {
                RunId = "other",
                GeneratedAtUtc = current.GeneratedAtUtc.AddDays(offset),
                Participants = [.. history[0].Participants.Select(p => p with { Verdict = RegressionVerdict.Suspected })]
            };
            var result = RegressionGate.Evaluate(current, [.. history, other], GateSeries.Baseline);
            Assert.Equal(3, result.BaselineRunCount);
            Assert.Equal(RegressionVerdict.Suspected, Subject(result).Verdict);
        }
    }

    [Test]
    public void IncompleteMetadataAndFixedOrderAreRejected()
    {
        var result = SyntheticRuns.Result(SyntheticRuns.Samples(1));
        void Reject(ComparisonResult invalid) =>
            Assert.Throws<ArgumentException>(() => RegressionGate.Evaluate(invalid, [], GateSeries.Baseline));

        Reject(result with { RunId = null! });
        Reject(result with { BenchmarkId = "wrong" });
        Reject(result with { DotNetSdkVersion = " " });
        Reject(result with { ExpectedTestCount = 0 });
        Reject(result with { GeneratedAtUtc = default });
        Reject(SyntheticRuns.Result(SyntheticRuns.Samples(1, rounds: 19)));

        var slots = result.Summaries.Select((summary, i) => (summary.Framework, Position: i + 1))
            .ToDictionary(entry => entry.Framework, entry => entry.Position);
        Reject(result with
        {
            Measurements = [.. result.Measurements.Select(m => m with { Position = slots[m.Framework] })]
        });
    }

    [Test]
    public void StoredMediansComeFromMeasurements()
    {
        var samples = SyntheticRuns.Samples(1);
        var current = SyntheticRuns.Result(samples);
        current = current with { Summaries = [.. current.Summaries.Select(s => s with { MedianMilliseconds = 0 })] };
        var record = RegressionGate.Evaluate(current, [], GateSeries.Baseline).Record;
        foreach (var entry in record.Participants)
        {
            Assert.Equal(RobustStatistics.Median(samples[entry.Framework]), entry.MedianMilliseconds);
        }
    }

    private static ParticipantAssessment Subject(GateResult result)
        => result.Assessments.Single(assessment => assessment.Framework == SyntheticRuns.Subject);

    private static HistoryRecord WithSubjectSamples(HistoryRecord record, double[] samples)
        => record with
        {
            Participants = [.. record.Participants.Select(participant =>
                participant.Framework == SyntheticRuns.Subject
                    ? participant with { SamplesMilliseconds = samples }
                    : participant)]
        };

    private static HistoryRecord WithoutSubject(HistoryRecord record)
        => record with
        {
            Participants = [.. record.Participants.Where(participant => participant.Framework != SyntheticRuns.Subject)]
        };
}
