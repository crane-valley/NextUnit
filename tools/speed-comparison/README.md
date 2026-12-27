# NextUnit Speed Comparison Tool

This tool compares the current NextUnit checkout with TUnit, MSTest, xUnit, and NUnit. One source
tree supplies shared test bodies while conditional aliases map attributes, data sources, and lifecycle
hooks to each framework's native API.

## Published cross-framework comparison

```bash
cd tools/speed-comparison
dotnet run -c Release --project Tests.Benchmark -- --round-robin 21
```

Round-robin mode is the source of the table in `docs/PERFORMANCE.md`. It:

1. Builds Release framework-dependent executables for all five frameworks and publishes matching
   Native AOT executables for NextUnit and TUnit.
2. Verifies that all seven executables pass all 127 tests.
3. Runs one excluded warm-up per participant.
4. Rotates the execution order for 21 measured rounds, so every participant occupies every position
   three times.
5. Writes a Markdown summary and raw per-round JSON data under `results/`.

The round count must be a positive multiple of seven. The default is 21.

### Short NextUnit runs

From the checkout root, run the following command with a round count from 1 to 100.

```sh
dotnet run -c Release --project tools/speed-comparison/Tests.Benchmark -- --startup 5
```

The speed comparison workflow records medians and individual samples in a separate job.
A missing or invalid measurement fails that job without blocking the comparison or its history.
Each command starts a new process. One warm-up per command is excluded.

- A one-test project measures startup with minimal user code.
- The shared 127-test suite measures host help, discovery with JSON output, one selected test
  and the full run. These are independent end-to-end timings. They include common startup
  work and different output costs, so adding or subtracting them does not isolate a phase.
- A 128th test checks a revision that changes on every edit. The build uses `--no-restore`.
  The rerun selects the edited UID and fails on a stale binary. The combined value is the
  sum of the two process times in each round, excluding the file write.

Only a disposable copy under `artifacts` is edited. Missing UIDs, failed tests, unexpected
counts or a timeout invalidate the run. These measurements do not enter the cross-framework
regression baseline. Use `TestExecutionBenchmarks` for in-process execution and allocations.

### Reading the comparison

The GitHub Actions summary and eligible pull-request comments show the regression verdict first.
The Native AOT table reports median time and standard deviation. The JIT table divides each median by
the NextUnit JIT median, so a ratio of 1.20× means the framework took 20% longer in that run.

Expand the sections below the tables for timing statistics, versions, the environment, the measurement
method and regression analysis. The regression check uses reference-normalized history. A warming
baseline means there is insufficient history to make a decision.

### Process deadlines

The sample benchmark and the comparison runners allow 900 seconds per build or publish and
120 seconds per test process. Set `NEXTUNIT_BENCHMARK_BUILD_TIMEOUT_SECONDS` and
`NEXTUNIT_BENCHMARK_RUN_TIMEOUT_SECONDS` to override the respective limits. Both accept a whole
number of seconds from 1 to 86400. The deadline includes reading redirected output. On timeout
the runner tries to terminate the live child and its descendants and reports the last 1024
characters from each stream. A detached descendant cannot be stopped through a parent that
has already exited. A pipe it keeps open still counts against the deadline.

## Regression detection

CI compares each round-robin run against a rolling history of earlier runs and fails the scheduled run only
when a regression is large, statistically significant, and repeated across two recorded runs. Pull-request
runs report against the same baseline without ever failing.

```bash
dotnet run -c Release --project Tests.Benchmark -- \
  --analyze-regression --history /path/to/round-robin-runtime.jsonl --series baseline
```

See [REGRESSION_GATE.md](REGRESSION_GATE.md) for the metric, the thresholds and their rationale, the history
store, and what to do when the gate fires.

## BenchmarkDotNet diagnostics

BenchmarkDotNet is retained for build measurements, Native AOT experiments, and detailed
within-framework distributions:

```bash
# Runtime distributions
dotnet run -c Release --project Tests.Benchmark -- --filter "*RuntimeBenchmarks*"

# Build benchmarks
dotnet run -c Release --project Tests.Benchmark -- --filter "*BuildBenchmarks*"
```

The checked-in MediumRun job uses two launches, ten warm-ups per launch, and fifteen measured
iterations per launch. Frameworks are benchmarked sequentially in this mode, so use round-robin mode
for the published cross-framework ranking.

Set `AUTOBUILD_AOT=true` to include the NextUnit and TUnit Native AOT benchmarks in BenchmarkDotNet
diagnostics. This republishes both executables during setup and stops on a publish failure. The
published round-robin comparison always includes both AOT participants.

## Unified suite

The suite produces 127 tests per framework:

| Category | Count | Description |
| -------- | ----: | ----------- |
| Async tests | 3 | Async/await patterns |
| Data-driven tests | 14 | Parameterization overhead |
| Scale tests | 18 | Varying computational work |
| Massive parallel tests | 50 | Default scheduling behavior |
| Matrix tests | 32 | Multi-dimensional parameterization |
| Setup/teardown operations | 10 | Per-test lifecycle hooks |

The test bodies are shared, but framework integration code cannot be byte-for-byte identical. Each
framework uses its own supported attributes, data representation, lifecycle model, discovery, and
scheduler. Those differences are part of the measured default integration.

## Runner normalization

- All participants target .NET 10 and run as standalone Microsoft.Testing.Platform executables.
- NextUnit and TUnit are measured as both framework-dependent and same-RID Native AOT executables.
- xUnit uses `xunit.v3.mtp-v2`; no compared framework uses the VSTest runner.
- Every measured process receives `--progress off --no-ansi` with stdout and stderr redirected.
- Telemetry is disabled for all processes.
- TUnit HTML report generation is disabled so TUnit alone does not perform extra artifact I/O.

See [BENCHMARKS.md](BENCHMARKS.md) and [the performance methodology](../../docs/PERFORMANCE.md) for
the controls and limitations.
