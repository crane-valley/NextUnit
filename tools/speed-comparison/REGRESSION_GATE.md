# Performance regression gate

The round-robin comparison measures NextUnit against TUnit, NUnit, MSTest, and xUnit on every weekly run
and on every pull request that touches `src/` or the tool itself. This document describes what turns those
measurements into a decision: where the history is stored, what counts as a regression, and what a
maintainer does when the gate fires.

The gate is deliberately hard to trip. A benchmark that fails the build on a single unlucky median gets
disabled within a month, so the design gives up detection speed to keep every failure worth reading.

## The metric

Wall-clock milliseconds are not comparable across weeks. A hosted runner varies by tens of percent between
images, neighbours, and CPU models, which swamps any framework change worth finding.

Every participant runs once per round on the same machine within a couple of seconds of the others, so the
gate compares participants rather than clocks. For each round, a participant's sample is divided by the
geometric mean of the reference participants measured in that same round:

```text
normalized(p, round) = elapsed(p, round) / geomean(elapsed(q, round) for q in same_mode_references(p))
```

The references are participants that are not NextUnit's and use the same execution mode: managed
participants use managed references; Native AOT reference names end with a space followed by `(AOT)`.
Dependencies are pinned. A machine that uniformly scales a mode moves its numerator and denominator
together and cancels out; AOT and managed startup need not scale equally. The geometric mean is the right
average here because the result is a ratio; an arithmetic mean would let the slowest reference dominate.

Only NextUnit's own participants are judged. The competing frameworks are measured, recorded, and reported,
but nothing about them can fail this repository's build.

## The rolling history

Recorded runs live on an orphan `benchmark-data` branch, in `history/round-robin-runtime.jsonl`, one JSON
object per line.

A branch rather than the alternatives: workflow artifacts expire, and a run older than the retention window
is simply gone; `actions/cache` entries are evicted after a week of disuse and whenever the repository
exceeds its cache budget, so a baseline could silently empty itself. A branch survives runner churn, is
reviewable in a pull request, and can be inspected with `git show`. JSON Lines rather than one document:
appending is a single line, a corrupt line damages one run instead of the file, and two runs are diffable
without a tool.

Each line records everything needed to interpret or re-analyse the run later:

| Field | Purpose |
| ----- | ------- |
| `SchemaVersion` | A reader skips lines written by another version rather than failing the gate |
| `MetricRevision` | How the run was measured, so a later change to the method cannot be compared across |
| `GeneratedAtUtc`, `RunId`, `Commit`, `Reference`, `Trigger` | Which run this was, and what produced it |
| `Environment` | Runner image and image build, OS, architecture, processor, processor count, SDK version, runtime version |
| `Rounds`, `ExpectedTestCount` | The workload the samples came from |
| `Participants[].Version` | The framework version each participant was measured at |
| `Participants[].SamplesMilliseconds` | Every raw sample, in round order, so the metric can be recomputed |
| `Participants[].Verdict` | What this run concluded, which is what lets a later run require a repeat |

The file keeps the most recent 100 runs. At the weekly cadence that is about two years, and it stays far
above the 20-run baseline window even if a second runner image is added later.

Appending is idempotent per run: a record replaces any line already stored for the same run and benchmark
rather than adding a second copy. A publishing job that retries after an uncertain push would otherwise
record one measurement twice, and the baseline would count it as two independent observations.

Repeated identical lines count once. Conflicting records for one benchmark and run ID stop analysis
with the line numbers. A record from another schema stays untouched if an append would replace it.
Malformed records in the current schema and missing schema versions are errors.

## Which runs are comparable

Only distinct runs recorded strictly before the candidate measurement can contribute to the baseline.
Runs with the same timestamp cannot establish which came first. Each participant must occupy each
position equally often in the current measurement. The comparison also requires a matching baseline key:

```text
round-robin-runtime | metric r4 | 127 tests | 21 rounds | ubuntu26 | X64 | sdk 11.0 | runtime 10.0 | references MSTest, NUnit, TUnit, TUnit (AOT), xUnit
```

The key holds the benchmark, its metric revision, the size and shape of the workload, the runner image
family, the process architecture, the SDK and runtime at **major.minor**, and the set of reference participants.
Local runs use the recorded OS description to distinguish machines without a hosted image name.

The metric revision is a hand-maintained number, `ComparisonResult.CurrentMetricRevision`. Counts cannot
catch every incompatible change: altering the warm-up policy, the arguments the measured processes receive,
what the samples are normalised against, or swapping which 127 tests run all leave the rest of the key
identical while changing what the number means. **Bump the revision in the same commit as any such change**,
which retires the old baseline instead of comparing across it.

The test count is in the key because resizing the suite changes the mix of startup, scheduling, and
execution that the ratio measures. The round count is in the key so a short manual dispatch cannot
displace a suspected run from the scheduled series. The rank test needs at least 8 samples per run.
A 7-round dispatch reports its normalized medians but cannot establish stability or regression. The
reference set is in the key because it is the denominator of the metric: dropping or adding a competing
framework changes what every number means. Adding or removing one of NextUnit's own participants does not
split the baseline.

Two things are deliberately **not** in the key.

**SDK and runtime patch versions.** Hosted images move them almost every week, so keying on them would
retire the baseline before it could ever arm, while same-mode normalization reduces common machine
movement. It does not guarantee that a patch affects every participant equally or prove the cause of any
observed shift.

**Reference framework versions.** These are dependency-managed and bump often enough that keying on them
would leave the gate disarmed most of the time. Multiple managed references dilute individual changes in
their geometric mean. Native AOT currently has only one reference, TUnit (AOT), so its changes are not
diluted and shared AOT regressions can cancel entirely. The report explicitly warns about that limitation
and retains an all-reference diagnostic: whenever a reference version differs from the most recent
comparable run, the report says so, which is the first thing to check when a finding looks surprising.

The exact SDK version, runtime version, image build, and every participant's framework version are recorded
on every line regardless, so any result can be traced back to them.

## Metric revision 4 and cross-mode context

Revision 1 used one denominator containing four managed references and one AOT reference for both modes.
This assumes their startup costs respond equally to environment changes. The October 2026 history shows
why that assumption is unsafe: both AOT participants moved relative to the mixed denominator while their
ratio remained within the effect-size threshold. This is evidence of confounding, not proof that a
particular SDK, runtime, or runner image caused it.

Revision 2 uses mode-matched references for the gate. The original all-reference calculation is still
reported as a **cross-mode diagnostic**, with the same effect-size, spread, and rank-test bars. It can
flag movement shared by AOT implementations that the primary ratio cannot see. It never confirms or fails:
history stores primary verdicts, which must not be reused as a different metric's confirmation chain.
Revision 3 keeps those ratios and checks the results of the shared workloads so optimized builds
retain their calculations.

Revision 4 switches all seven executables to `--progress off --no-ansi`. The pinned frameworks
now use Microsoft.Testing.Platform 2.5.3, which emits a warning on every invocation of the old
`--no-progress` option. Both comparisons start a new baseline so emitting that warning cannot
affect the comparison across revisions. Older measurements stay in history.

A stable primary ratio is not a claim of unchanged absolute performance. Review raw timings, the diagnostic,
reference versions, and environment metadata together; a diagnostic shift warrants investigation.
If a mode has no reference, its primary verdict is `InsufficientBaseline`, not a cross-mode fallback.

The revision bump preserves all old history but excludes revisions 1 and 2 from the new baseline. No old
`Suspected` or `Confirmed` verdict is carried over, and no historical line is rewritten or deleted.
The analyzer rejects old-revision result files rather than relabeling them with new calculations.
The new gate is explicitly warming up until three revision-3 baseline runs have been recorded; the fourth
can first be suspected and a subsequent run can confirm. Historical recalculation is useful validation,
but is not a replacement baseline and must not be published by merely changing revision numbers.

## What counts as a regression

A run has to clear three independent bars before it is even flagged.

| Bar | Threshold | Why |
| --- | --------- | --- |
| Effect size | at least 5% slower than the baseline median | The workload is startup-heavy and measured end to end. Below this, a change is not distinguishable from ordinary variation in process start cost. |
| Robust spread | at least 3 robust standard deviations above the baseline median | Measured across baseline **run medians**, which are independent observations, so the bar reflects the run-to-run movement this configuration actually exhibits. A noisy baseline raises its own bar. |
| Rank test | one-sided Mann-Whitney U at p < 0.01 | Distribution-free, so it does not assume normally distributed timings, and robust to the occasional outlier a process benchmark always produces. |

The tables report separate one-sided p-values for slower and faster measurements. A change must
clear the rank test in the same direction as the change in median.

The spread bar and the rank test look at different things on purpose. The spread bar asks whether the run
sits outside normal run-to-run movement, using one median per recorded run. The rank test asks whether the
shift is consistent, using the pooled per-round samples of the baseline window. Samples within a run are
correlated, which flatters the rank test, so its significance level is stricter than the customary 0.05 and
it never decides anything on its own.

The baseline is the most recent 20 comparable runs, and the gate stays disarmed below 3. Two runs cannot
show a spread, so a gate armed on them would be guessing at what counts as noise.

## Repetition, and why a pull request never fails on performance

Clearing all three bars produces **Suspected**, which reports and passes. The build fails only at
**Confirmed**, which additionally requires that the recorded run before it was also flagged.

Confirmation reads the immediately preceding comparable run and no further back. Gated participants are not
part of the baseline key, so one can be dropped and later restored; carrying a verdict across the runs in
between would confirm a repeat that never happened. A missing, incomplete, or invalid sample series for
that participant or a required reference also breaks confirmation. Earlier usable runs still contribute
to the baseline statistics.

This falls out of one rule rather than a special case. A run is in the baseline series only if it will
actually be appended, which means a non-pull-request run on `main`. Every other run, whether a pull request
or a manual dispatch on a side branch, has no predecessor in its own series and therefore cannot reach
Confirmed. That is the intended behaviour twice over:

- Pull-request runs deliberately do not write history. A pull request measures unmerged code, so appending
  it would contaminate the baseline that the default branch is judged against, and two pushes to the same
  branch would count as a "repeat" of a regression the default branch never had.
- A pull-request run reports against the baseline in the job summary. Eligible same-repository pull
  requests also receive a comment. A suspected regression invites investigation and leaves the gate open.

At the weekly cadence a real regression therefore turns the scheduled run red two weeks after it lands.
A maintainer who does not want to wait can trigger the workflow manually **on `main`**: a dispatch there
appends to the history like a scheduled run, so a second dispatch confirms immediately. A dispatch on any
other branch reports without appending, exactly like a pull request.

## Verdicts

| Verdict | Meaning | Effect |
| ------- | ------- | ------ |
| `InsufficientBaseline` | Fewer than 3 usable runs or fewer than 8 valid current samples | Reports, passes |
| `Stable` | Within the thresholds | Reports, passes |
| `Improved` | Faster by the same three bars, mirrored | Reports, passes |
| `Suspected` | Cleared all three bars without confirming a repeat | Reports, passes |
| `Confirmed` | Cleared all three bars, and so did the recorded run before it | **Fails the job** |

## Running it locally

The gate reads the result the round-robin has just written. The default input must match the
GitHub Actions run ID and commit in CI. Locally it must be a local measurement from the same
commit. A commit check cannot detect uncommitted edits, so measure again after changing the code.
To inspect a saved snapshot or run outside a Git checkout where the commit cannot be verified,
name the file explicitly with `--result path/to/runtime-comparison.json`.

Run the commands in order for a new measurement.

```bash
dotnet run -c Release --project tools/speed-comparison/Tests.Benchmark -- --round-robin 21

dotnet run -c Release --project tools/speed-comparison/Tests.Benchmark -- \
  --analyze-regression --history /path/to/round-robin-runtime.jsonl --series baseline
```

`--analyze-regression` writes `results/REGRESSION_REPORT.md` and `results/history-record.json`, prints the
report, and exits non-zero for invalid input or a confirmed regression. Omitting `--history` analyses against
an empty baseline. An explicitly named history file must exist. An empty file is useful for seeing the
report format. `--series pull-request` reproduces what a pull request would report.

Use `--assessment <file.json>` to export the per-mode verdicts, thresholds and diagnostic data used by
the workflow. The export includes the run ID, commit and measurement time so the summary can match it
to the runtime data. The CLI writes this optional file even for a confirmed regression.

Outside the checkout, run the built CLI with explicit `--result`, `--report` and `--record` paths.
Use distinct paths for every input and output, including `--history` when supplied. Analysis alone
leaves the history unchanged. To grow a local history, append each record after analysing it:

```bash
dotnet run -c Release --project tools/speed-comparison/Tests.Benchmark -- \
  --append-history --history /path/to/round-robin-runtime.jsonl \
  --record tools/speed-comparison/results/history-record.json
```

The decision logic is covered by `SpeedComparison.Analysis.Tests`, which runs as part of
`dotnet test --solution NextUnit.slnx`.

## Operating the gate

**A confirmed regression that is real.** Fix it. The scheduled run stays red while the regression persists,
because the run before it keeps corroborating.

**A confirmed regression that is an accepted cost.** The history is a git branch, so accepting a new
performance level means retiring the baseline that predates it: truncate
`history/round-robin-runtime.jsonl` on `benchmark-data`, or delete the branch. The next three scheduled
runs rebuild a baseline at the new level, and the gate arms again on top of it. Left alone, the rolling
window absorbs the change eventually, but deliberately retiring the baseline is faster and leaves a
reviewable commit explaining the decision.

**The gate never arms.** Check the baseline key printed in the report. If it changes on every run, a
dimension of the key is churning; the reference set or the runner image family is the usual cause.

**A finding that arrives with a dependency bump.** The report lists any reference framework whose version
moved since the last comparable run. A competing framework getting materially faster raises the ratios of
participants sharing its mode. That is a possible denominator effect, not proof that NextUnit is
unchanged. Investigate both sides; retire the baseline only after explicitly accepting the changed comparison.

**The history branch is not being written.** The `publish-history` job runs only for non-pull-request events
on `main`, and needs `benchmark-data` to be unprotected so `GITHUB_TOKEN` can push to it.

**A gap in the history would be worse than a red job**, so the paths that could hide one fail closed. The
fetch step distinguishes an absent branch from an unreachable remote and fails on the latter rather than
analysing against an empty baseline; and if the benchmark wrote a record that then fails to reach
`publish-history`, that job fails rather than skipping the run. Both would otherwise break the confirmation
chain silently and postpone a real regression by weeks.

## Workflow shape

One workflow, `speed-comparison.yml`, keeps its existing weekly schedule and path-filtered pull-request run.
No second scheduled comparison was added.

- `benchmark` fetches the history, measures, analyses, reports, and prepares the updated history with
  read-only permissions. A confirmed regression still produces a record before the job fails.
- `publish-history` checks the artifact digest and commits only the prepared history to `benchmark-data`.
  It refetches after a rejected push and retries only if the baseline is unchanged. If another run
  changed the history, rerun the whole workflow to measure against that baseline. A workflow-level
  concurrency group normally prevents this race.
- `summary` reads size-limited JSON artifacts without checking out code. It validates the run identity,
  participant names and summary statistics, then builds the job summary from a fixed Markdown template.
  A missing or mismatched assessment leaves the timings visible and the verdict unavailable.
  Missing or invalid measurements suppress the comment. The original reports remain in the artifact.
- `comment` posts the summary on same-repository pull requests other than Dependabot runs. Only this job
  can write comments. It receives the formatted body as data and never downloads artifacts or runs PR code.
