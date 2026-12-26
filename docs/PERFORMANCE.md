# Performance

NextUnit discovers tests at compile time and invokes generated delegates at runtime. The comparison
below measures complete test-process wall-clock time, including process startup, discovery,
execution, and result reporting. It is a startup-heavy workload, not an isolated assertion or
steady-state throughput microbenchmark.

The sample and comparison runners apply separate [process deadlines](../tools/speed-comparison/README.md#process-deadlines)
to builds and test runs.

## Cross-framework comparison

The [PR #335 run](https://github.com/crane-valley/NextUnit/actions/runs/50954937627) measured
the [benchmark source](https://github.com/crane-valley/NextUnit/tree/a7aaeab31a6a2087415c2c9a4888870fa8dba8c7)
on December 22, 2026. GitHub Actions tested merge commit `18df4c6`, whose tree matched PR head
`a7aaeab`. NextUnit was built from this checkout. Its assembly version was 4.1.0, and the checkout
included changes made after the 4.1.0 release.

The Ubuntu 26.04.1 LTS x64 runner used .NET SDK 11.0.101 and runtime 10.0.16. Each executable
passed all 127 tests in the shared suite on every run. One warm-up per participant was excluded
before measuring 21 rounds. The NUnit integration used NUnit3TestAdapter 6.4.0.

### Framework-dependent executables

| Framework | Version | Runs | Mean | Median | StdDev | Median / NextUnit |
| --------- | ------- | ---: | ---: | -----: | -----: | ----------------: |
| NextUnit | PR #335 checkout (4.1.0 assembly) | 21 | 391.65 ms | 390.84 ms | 6.04 ms | 1.00× |
| MSTest | 4.5.3 | 21 | 466.11 ms | 464.70 ms | 5.27 ms | 1.19× |
| TUnit | 1.95.9 | 21 | 484.04 ms | 480.28 ms | 11.78 ms | 1.23× |
| NUnit | 5.0.0 | 21 | 591.95 ms | 589.56 ms | 9.29 ms | 1.51× |
| xUnit | 4.0.4 | 21 | 666.68 ms | 666.32 ms | 4.72 ms | 1.70× |

Lower is faster. A ratio of 1.19× means a median elapsed time 19% longer than the
framework-dependent NextUnit median in this run.

### Native AOT executables

| Framework | Version | Runs | Mean | Median | StdDev |
| --------- | ------- | ---: | ---: | -----: | -----: |
| NextUnit | PR #335 checkout (4.1.0 assembly) | 21 | 15.37 ms | 15.32 ms | 0.62 ms |
| TUnit | 1.95.9 | 21 | 20.67 ms | 20.67 ms | 0.70 ms |

The harness includes two Native AOT builds. Its scope does not indicate which other frameworks
support AOT. Compare these rows within the same deployment mode. The ratio column in the raw
generated summary uses the framework-dependent NextUnit median for every row.

This was the first successful run of [metric revision 4](../tools/speed-comparison/REGRESSION_GATE.md#metric-revision-4-and-cross-mode-context)
on the pull request. The gate had no comparable history yet. See the
[ongoing comparisons](https://github.com/crane-valley/NextUnit/actions/workflows/speed-comparison.yml)
for subsequent measurements.

## PR #160 within-framework comparison

PR #160 changed generated invocation, execution-state allocation, analyzer caching, VSTest lookup,
and scheduler batching. To isolate those changes from cross-framework and host differences, the
same BenchmarkDotNet harness was applied to the pre-change commit `f2dacac` and PR head `7d251a3`,
then run sequentially on Windows 11, .NET SDK 10.0.302 / runtime 10.0.10, and an Intel Core
i5-13500:

| Benchmark | Scale | Before (`f2dacac`) | PR #160 (`7d251a3`) | Change |
| --------- | ----: | -----------------: | -------------------: | -----: |
| Scheduler batch creation | 100 tests | 25.815us | 19.247us | 25.4% faster |
| Scheduler batch creation | 1,000 tests | 264.878us | 208.315us | 21.4% faster |
| Scheduler batch creation | 10,000 tests | 6.906ms / 27,629,003 B | 3.372ms / ~2,387,517 B | 51.2% faster / 91.4% less allocation |
| Sample-suite process execution | 376 tests | 2.578s | 2.119s | 17.8% faster |

The scheduler measurements used three warm-ups and three measured iterations. The sample-suite
benchmark used three warm-ups and ten configured iterations; BenchmarkDotNet excluded one PR-side
outlier. The sample-suite timing includes process startup and test execution. Its allocation
diagnostic covers only the benchmark host process, not the child test process, so no allocation
comparison is reported for that row.

## Deferred data source enumeration

`[TestData(..., DeferredEnumeration = true)]` moves row enumeration from discovery to execution. The
`DataSourceExpansionBenchmarks` harness measures the three pieces separately on Windows 11, .NET SDK
10.0.302 / runtime 10.0.10, and an Intel Core i5-13500, with ten measured iterations per case:

| Benchmark | 100 rows | 1,000 rows | 10,000 rows | Allocated at 10,000 rows |
| --------- | -------: | ---------: | ----------: | -----------------------: |
| Discovery: eager expansion of every row | 69.550us | 608.750us | 5.767ms | 9,407.88 KB |
| Discovery: deferred placeholder only | 8.600us | 11.300us | 18.050us | 1.3 KB |
| Execution: deferred fan-out into rows | 66.500us | 589.750us | 5.982ms | 9,407.74 KB |
| Execution: deferred async fan-out into rows | 71.550us | 680.800us | 6.408ms | 9,642.30 KB |

Medians are reported. These operations run in microseconds, so a single JIT warm-up iteration
dominates the arithmetic mean; the medians above are the representative figures, and the means are
kept out for that reason rather than because they were unflattering.

Two properties are what the benchmark exists to prove. Deferred discovery is flat in both time and
allocation: 1.3 KB and under twenty microseconds whether the source can produce 100 rows or 10,000,
because the member is never called. And deferral moves work rather than multiplying it -- the
execution fan-out costs what eager discovery would have cost, allocating 9,407.74 KB against eager's
9,407.88 KB at 10,000 rows, so the expander holds the rows once rather than materializing them and
then mapping them into a second collection.

These figures cover the expander, which is where an intermediate collection proportional to the
source could appear. They do not include the execution engine's merge of an expanded group into the
run's single test case list, which copies one reference per row into a list the run needs anyway.

The asynchronous fan-out is measured separately because it is the path where a second such collection
could appear: its rows arrive one at a time through an enumerator rather than as a ready collection,
so it projects each row into a test case as it arrives instead of materializing every row first. Its
2.5% allocation overhead at 10,000 rows is the async enumerator machinery -- roughly 24 bytes per row
-- not a second copy of the source.

## Cross-framework methodology and anti-bias controls

- All seven participants target .NET 10 and run as native Microsoft.Testing.Platform executables.
  Five use Release framework-dependent builds; NextUnit (AOT) and TUnit (AOT) use Release Native AOT
  publishes for the same host runtime identifier. xUnit uses `xunit.v3.mtp-v2` 4.0.4.
- Test bodies are shared. Attributes, data sources, and lifecycle hooks use each framework's native
  equivalent, so their integration overhead remains part of the result.
- One warm-up per participant is excluded. The 21 measured rounds use a cyclic order, making every
  participant occupy each of the seven execution positions exactly three times.
- Build, restore, and Native AOT publish time are excluded from runtime samples for every participant.
- Standard output and error are redirected. Every executable receives `--progress off --no-ansi`, and
  platform telemetry is disabled.
- TUnit's default HTML report is disabled because no other compared framework writes an HTML artifact
  during the run. Leaving that extra file I/O enabled would measure reporting policy rather than the
  common test lifecycle.
- Raw timings retain the round and execution position. No measured sample is manually removed.

See the [generated summary](../tools/speed-comparison/results/RUNTIME_COMPARISON.md) and
[raw measurements](../tools/speed-comparison/results/runtime-comparison.json).

## Limitations

- The suite contains many small tests, so process startup and discovery dominate. Larger or I/O-bound
  suites may rank differently.
- Default framework scheduling is intentionally preserved. This compares default package integration,
  not a forced common concurrency algorithm or isolated execution-engine primitive.
- Framework-dependent and Native AOT rows answer different deployment questions. Their difference
  includes runtime startup and packaging mode, so it must not be attributed only to framework code.
- Each run builds NextUnit from its checkout and uses pinned packages for the other frameworks.
- Results are specific to one machine and one operating-system state. Treat the ratios as evidence for
  this workload, not a universal performance guarantee.
- Performance does not measure feature breadth, IDE behavior, ecosystem maturity, or migration cost.

## Reproducing results

Start each Bash block at the repository root. Metric revision 4 uses `--progress off --no-ansi`
with Microsoft.Testing.Platform 2.5.3 across all seven executables. Revision 3 introduced checks
on shared computation results so optimized builds retain the workload. The historical PR #160
within-framework comparison predates those changes.
The sample-suite measurement now runs the built executable directly and validates all 410 tests
including platform-specific skips. The engine microbenchmark also counts each reported outcome.
Keep earlier `dotnet run` timings and engine timings without outcome tracking separate.

```bash
dotnet run -c Release --project tools/speed-comparison/Tests.Benchmark -- --round-robin 21
```

The round count must be a positive multiple of seven so each participant occupies every execution
position equally. The command builds five framework-dependent executables, publishes two Native AOT
executables, verifies 127 passing tests from each, writes the Markdown summary, and stores every raw
measurement as JSON.

Run the scheduler and complete sample-suite benchmarks used for within-framework regression checks:

```bash
dotnet run -c Release --project benchmarks/NextUnit.Benchmarks/NextUnit.Benchmarks.csproj -- \
  --filter "*ParallelSchedulerBenchmarks*" --job short
dotnet run -c Release --no-build --project benchmarks/NextUnit.Benchmarks/NextUnit.Benchmarks.csproj -- \
  --filter "*TestSuiteExecutionBenchmarks*"
```

The scheduler benchmarks cover independent tests, dependency chains, distinct constraint keys
and overlapping keys. Compare each method against its own history. `PlanAndBatchAsync` includes
planning from the selected descriptors and verifies the case count. `CreateExecutionBatchesAsync`
starts with a dependency graph prepared outside the timed operation.

BenchmarkDotNet also remains available for cross-framework distribution analysis and build
benchmarks:

```bash
dotnet run -c Release --project tools/speed-comparison/Tests.Benchmark -- --filter "*RuntimeBenchmarks*"
```

Set `AUTOBUILD_AOT=true` to include Native AOT NextUnit and TUnit in BenchmarkDotNet diagnostic runs.
Round-robin mode always publishes and measures both AOT participants.

## Regression detection

CI keeps a rolling history of round-robin runs on a `benchmark-data` branch and compares each new run
against the comparable runs recorded before it. To survive hosted-runner noise, the comparison is made on
per-round ratios against the competing frameworks measured on the same machine rather than on raw
milliseconds. The scheduled run fails only for a regression that is at least 5% slower, exceeds three
robust standard deviations of the observed run-to-run spread, clears a one-sided Mann-Whitney U test at
p &lt; 0.01, and repeats across two recorded runs. A pull-request run reports against the same baseline and
never fails on performance.

See [the regression gate reference](../tools/speed-comparison/REGRESSION_GATE.md) for the thresholds, their
rationale, and how to accept an intentional change.
