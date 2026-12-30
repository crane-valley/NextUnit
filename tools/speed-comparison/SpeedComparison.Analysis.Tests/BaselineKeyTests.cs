using NextUnit;

namespace SpeedComparison.Analysis.Tests;

public class BaselineKeyTests
{
    [Test]
    public void AMeasuredRunAndItsRecordProduceTheSameKey()
    {
        var samples = SyntheticRuns.Samples(seed: 1);
        var measured = BaselineKey.For(SyntheticRuns.Result(samples));
        var recorded = BaselineKey.For(SyntheticRuns.Record(samples, "run-1", DateTimeOffset.UnixEpoch));

        Assert.Equal(measured, recorded);
    }

    [Test]
    public void PatchLevelVersionsStayComparable()
    {
        var samples = SyntheticRuns.Samples(seed: 1);
        var first = BaselineKey.For(SyntheticRuns.Result(samples, sdkVersion: "10.0.302", runtime: ".NET 10.0.10"));
        var second = BaselineKey.For(SyntheticRuns.Result(samples, sdkVersion: "10.0.415", runtime: ".NET 10.0.14"));

        Assert.Equal(first, second);
    }

    [Test]
    public void AMinorVersionChangeStartsANewBaseline()
    {
        var samples = SyntheticRuns.Samples(seed: 1);
        var first = BaselineKey.For(SyntheticRuns.Result(samples, runtime: ".NET 10.0.10"));
        var second = BaselineKey.For(SyntheticRuns.Result(samples, runtime: ".NET 11.0.1"));

        Assert.NotEqual(first, second);
    }

    [Test]
    public void ADifferentRunnerImageStartsANewBaseline()
    {
        var samples = SyntheticRuns.Samples(seed: 1);
        var first = BaselineKey.For(SyntheticRuns.Result(samples, runnerImage: "ubuntu24"));
        var second = BaselineKey.For(SyntheticRuns.Result(samples, runnerImage: "windows2025"));

        Assert.NotEqual(first, second);
    }

    [Test]
    public void ChangingTheReferenceSetStartsANewBaseline()
    {
        var samples = SyntheticRuns.Samples(seed: 1);
        var reduced = samples.Where(entry => entry.Key != "xUnit").ToDictionary(StringComparer.Ordinal);

        Assert.NotEqual(BaselineKey.For(SyntheticRuns.Result(samples)), BaselineKey.For(SyntheticRuns.Result(reduced)));
    }

    [Test]
    public void AddingAGatedParticipantKeepsTheBaseline()
    {
        var samples = SyntheticRuns.Samples(seed: 1);
        var extended = new Dictionary<string, double[]>(samples, StringComparer.Ordinal)
        {
            ["NextUnit (AOT)"] = [.. samples[SyntheticRuns.Subject].Select(value => value / 10)]
        };

        Assert.Equal(BaselineKey.For(SyntheticRuns.Result(samples)), BaselineKey.For(SyntheticRuns.Result(extended)));
    }

    [Test]
    public void ResizingTheWorkloadStartsANewBaseline()
    {
        var samples = SyntheticRuns.Samples(seed: 1);
        var first = BaselineKey.For(SyntheticRuns.Result(samples));
        var second = BaselineKey.For(SyntheticRuns.Result(samples) with { ExpectedTestCount = 200 });

        Assert.NotEqual(first, second);
    }

    [Test]
    public void ANewMetricRevisionStartsANewBaseline()
    {
        var samples = SyntheticRuns.Samples(seed: 1);
        var first = BaselineKey.For(SyntheticRuns.Result(samples));
        var second = BaselineKey.For(SyntheticRuns.Result(samples) with { MetricRevision = ComparisonResult.CurrentMetricRevision + 1 });

        Assert.NotEqual(first, second);
    }

    [Test]
    public void ADifferentRoundCountStartsANewBaseline()
    {
        var samples = SyntheticRuns.Samples(seed: 1);
        var first = BaselineKey.For(SyntheticRuns.Result(samples));
        var second = BaselineKey.For(SyntheticRuns.Result(samples) with { Rounds = 7 });

        Assert.NotEqual(first, second);
    }

    [Test]
    public void AShortDispatchCannotDisplaceTheRecordedChain()
    {
        var history = SyntheticRuns.Baseline(10);
        var shortRun = SyntheticRuns.Result(SyntheticRuns.Samples(seed: 100, rounds: 5));

        var result = RegressionGate.Evaluate(shortRun, history, GateSeries.Baseline);

        Assert.Equal(0, result.BaselineRunCount);
        Assert.Equal(
            RegressionVerdict.InsufficientBaseline,
            result.Assessments.Single(assessment => assessment.Framework == SyntheticRuns.Subject).Verdict);
    }

    [Test]
    public void AReferenceFrameworkUpgradeKeepsTheBaseline()
    {
        var samples = SyntheticRuns.Samples(seed: 1);
        var upgraded = SyntheticRuns.Result(samples);
        upgraded = upgraded with
        {
            Summaries = [.. upgraded.Summaries.Select(summary =>
                summary.Framework == "TUnit" ? summary with { Version = "2.0.0" } : summary)]
        };

        Assert.Equal(BaselineKey.For(SyntheticRuns.Result(samples)), BaselineKey.For(upgraded));
    }

    [Test]
    public void LocalMeasurementsFromDifferentSystemsCannotConfirmOneAnother()
    {
        var samples = SyntheticRuns.Samples(1);
        var linux = SyntheticRuns.Record(samples, "local-linux", DateTimeOffset.UnixEpoch, runnerImage: "local");
        var current = SyntheticRuns.Result(samples, runnerImage: "local");
        Assert.Equal(BaselineKey.For(linux), BaselineKey.For(current));
        var windows = current with { OperatingSystem = "Microsoft Windows 10.0" };
        Assert.Equal(0, RegressionGate.Evaluate(windows, [linux], GateSeries.Baseline).BaselineRunCount);
    }

    [Test]
    public void TheKeyNamesTheDimensionsItSplitsOn()
    {
        var key = BaselineKey.For(SyntheticRuns.Result(SyntheticRuns.Samples(seed: 1)));

        Assert.Contains(ComparisonResult.RoundRobinBenchmarkId, key);
        Assert.Contains("127 tests", key);
        Assert.Contains("ubuntu24", key);
        Assert.Contains("sdk 10.0", key);
        Assert.Contains("runtime 10.0", key);
        Assert.Contains("references MSTest, NUnit, TUnit, xUnit", key);
    }
}
