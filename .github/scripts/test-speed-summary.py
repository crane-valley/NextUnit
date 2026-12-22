"""Check presentation edge cases and the JSON emitted in the current PR run."""

from copy import deepcopy
import math
from itertools import takewhile
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import textwrap
import unittest


root = Path(__file__).resolve().parents[2]
workflow = root / ".github/workflows/speed-comparison.yml"


def renderer():
    # Run the exact inline step. The isolated summary job cannot import code from a PR checkout.
    step = workflow.read_text(encoding="utf-8").split("      - name: Render benchmark results\n", 1)[1]
    script = step.split("        run: |\n", 1)[1].splitlines()
    return textwrap.dedent("\n".join(takewhile(lambda line: not line.strip() or line.startswith("          "), script)))


def assessment(mode):
    return dict(Framework=mode, CurrentSampleCount=21, CurrentNormalizedMedian=0.75,
                BaselineRunCount=0, Verdict="InsufficientBaseline")


class SummaryTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.work = Path(temp.name)
        self.results = self.work / "results"
        self.results.mkdir()
        self.output = self.work / "output.txt"
        self.summary = self.work / "summary.md"
        (self.work / "render.py").write_text(renderer(), encoding="utf-8")

        names = ("NextUnit (AOT)", "TUnit (AOT)", "NextUnit", "TUnit", "NUnit", "MSTest", "xUnit")
        self.run_data = dict(
            BenchmarkId="round-robin-runtime", MetricRevision=4, RunnerImage="ubuntu26",
            RunId="123", Commit="a" * 40, Rounds=21, ExpectedTestCount=127,
            GeneratedAtUtc="2026-08-01T12:00:00+00:00", OperatingSystem="Ubuntu", Architecture="X64",
            DotNetSdkVersion="10.0.100", Runtime=".NET 10.0.1", Processor="X64",
            Summaries=[dict(Framework=name, Version="1.0.0", Runs=21, MeanMilliseconds=value,
                            MedianMilliseconds=value, MinimumMilliseconds=value - 2,
                            MaximumMilliseconds=value + 2, StandardDeviationMilliseconds=1.5,
                            RelativeToNextUnit=99)
                       for name, value in zip(names, (10, 20, 200, 400, 300, 250, 500))])
        self.gate = dict(RunId="123", Commit="a" * 40, GeneratedAtUtc=self.run_data["GeneratedAtUtc"],
                         Series="PullRequest", MinimumBaselineRuns=3, MinimumComparableSamples=8,
                         BaselineRunCount=0, ReferenceVersionChanges=[], SkippedRecordCount=0,
                         MinimumRelativeChange=0.05, RobustDeviationMultiple=3, SignificanceLevel=0.01,
                         Assessments=[assessment("NextUnit (AOT)"), assessment("NextUnit")])
        self.gate["CrossModeAssessments"] = deepcopy(self.gate["Assessments"])

    def render(self, report=True, series="pull-request", status="success", run_id="123", commit="a" * 40):
        (self.results / "runtime-comparison.json").write_text(json.dumps(self.run_data), encoding="utf-8")
        if self.gate is not None:
            (self.results / "regression-assessment.json").write_text(json.dumps(self.gate), encoding="utf-8")
        env = dict(os.environ, GITHUB_RUN_ID=run_id, GITHUB_SHA=commit, SERIES=series,
                   BENCHMARK_STATUS=status, GITHUB_OUTPUT=str(self.output), GITHUB_STEP_SUMMARY=str(self.summary))
        subprocess.run([sys.executable, "-I", "render.py"], env=env, cwd=self.work,
                       stdout=subprocess.PIPE, check=True, timeout=15)
        text = self.summary.read_text(encoding="utf-8")
        self.assertIn(f"**Benchmark job** · {status}", text)
        if not report:
            self.assertFalse(self.output.exists())
            self.assertIn("No valid benchmark measurements", text)
            return
        line, = self.output.read_text(encoding="utf-8").splitlines()
        self.assertTrue(line.startswith("body="))
        body = json.loads(line.removeprefix("body="))
        self.assertTrue(text.startswith(body + "\n"))
        return body

    @unittest.skipUnless(os.environ.get("MEASURED_RESULTS"), "Requires the workflow's measured run")
    def test_measured_artifacts_render_without_rewriting_fields(self):
        folder = Path(os.environ["MEASURED_RESULTS"])
        self.run_data = json.loads((folder / "runtime-comparison.json").read_text(encoding="utf-8"))
        self.gate = json.loads((folder / "regression-assessment.json").read_text(encoding="utf-8"))
        body = self.render(run_id=os.environ["GITHUB_RUN_ID"], commit=os.environ["GITHUB_SHA"],
                           series=os.environ.get("SERIES", "pull-request"))
        self.assertIn("### Native AOT", body)
        self.assertIn("### JIT", body)
        self.assertIn("<summary>Regression analysis</summary>", body)
        self.assertEqual(self.run_data["MetricRevision"], 4)
        self.assertIn("--progress off --no-ansi", self.run_data["Methodology"])
        self.assertIn("--progress off --no-ansi", body)
        for row in self.run_data["Summaries"]:
            self.assertIn(f"{row['MedianMilliseconds']:.2f} ms", body)

    def test_runner_arguments_match_the_metric_revision(self):
        self.run_data["Methodology"] = "untrusted-method-text"
        body = self.render()
        self.assertIn("--progress off --no-ansi", body)
        self.assertNotIn("untrusted-method-text", body)
        self.assertNotIn("--no-progress", body)

    def test_previous_revision_uses_the_legacy_flag(self):
        self.run_data["MetricRevision"] = 3
        self.assertIn("--no-progress --no-ansi", self.render())

    def test_unknown_revision_does_not_guess_the_progress_flag(self):
        self.run_data["MetricRevision"] = 5
        body = self.render()
        self.assertNotIn("--progress", body)
        self.assertNotIn("--no-progress", body)

    def test_two_mode_tables_and_collapsed_details(self):
        self.run_data["Summaries"].reverse()
        body = self.render()
        aot, jit = body.split("<details>")[0].split("### JIT")
        self.assertLess(aot.index("Baseline warming up"), aot.index("### Native AOT"))
        self.assertIn("127 tests · 21 measured runs", aot)
        self.assertIn("| **NextUnit** | **10.00 ms** | 1.50 ms |", aot)
        self.assertIn("| **NextUnit** | **200.00 ms** | 1.00× |", jit)
        self.assertIn("| NUnit | 300.00 ms | 1.50× |", jit)
        self.assertNotIn("NUnit", aot)
        self.assertNotIn("AOT", jit)
        self.assertNotIn("99.00×", body)
        self.assertEqual(body.count("<details>"), 3)
        self.assertEqual(body.count("</details>"), 3)
        for heading in ("Timing statistics and versions", "Environment and method", "Regression analysis"):
            self.assertIn(f"<summary>{heading}</summary>\n\n", body)
        self.assertNotIn("~~~~", body)

    def evaluate(self, row, verdict):
        self.gate["BaselineRunCount"] = 5
        row.update(BaselineRunCount=4, Verdict=verdict, BaselineNormalizedMedian=0.6, RelativeChange=0.25,
                   BaselineRobustDeviation=0.003, RegressionProbability=0.00001, ImprovementProbability=0.99999)

    def test_partial_and_diagnostic_evidence_keep_their_own_labels(self):
        self.evaluate(self.gate["Assessments"][0], "Stable")
        self.gate["Assessments"][1]["CurrentSampleCount"] = 4
        self.evaluate(self.gate["CrossModeAssessments"][1], "Suspected")
        body = self.render()
        header = body.split("### Native AOT")[0]
        self.assertIn("AOT — Stable", header)
        self.assertIn("JIT — Too few samples", header)
        self.assertIn("Investigate the cross-mode shift", header)
        self.assertNotIn("Confirmed regression", body)
        self.assertIn("+25.0%", body)
        self.assertIn("<0.0001", body)
        self.assertIn(">0.9999", body)

    def test_confirmed_regression_survives_a_failed_baseline_job(self):
        self.gate["Series"] = "Baseline"
        self.evaluate(self.gate["Assessments"][1], "Confirmed")
        self.gate["ReferenceVersionChanges"] = ["NUnit 4.5.0 -> 4.6.1"]
        body = self.render(series="baseline", status="failure")
        self.assertIn("JIT — Confirmed regression", body.split("### Native AOT")[0])
        self.assertIn("NUnit 4.5.0", body)
        self.assertIn("4.6.1", body)

    def test_missing_analysis_preserves_times_without_suggesting_a_pass(self):
        self.gate = None
        body = self.render(status="failure")
        self.assertIn("Regression analysis unavailable", body)
        self.assertIn("### JIT", body)
        self.assertNotIn("Stable", body)

    def test_non_string_timestamp_suppresses_invalid_measurements(self):
        self.run_data["GeneratedAtUtc"] = None
        self.render(report=False)

    def test_malformed_assessment_timestamp_keeps_the_timings(self):
        self.gate["GeneratedAtUtc"] = 1
        body = self.render()
        self.assertIn("Regression analysis unavailable", body)
        self.assertIn("### JIT", body)

    def test_probability_stays_below_the_decision_threshold_after_formatting(self):
        row = self.gate["Assessments"][0]
        self.evaluate(row, "Suspected")
        row["RegressionProbability"] = 0.00999
        self.assertIn("p (slower) <0.01", self.render())

    def test_another_measurement_cannot_supply_the_verdict(self):
        self.gate["GeneratedAtUtc"] = "2026-01-01T00:00:00Z"
        self.assertIn("Regression analysis unavailable", self.render())

    def test_utc_suffixes_and_cpu_frequency_are_preserved(self):
        self.run_data["GeneratedAtUtc"] = "2026-01-01T00:00:00Z"
        self.gate["GeneratedAtUtc"] = "2026-01-01T00:00:00.0000000+00:00"
        self.run_data["Processor"] = "Example CPU @ 2.80GHz"
        body = self.render()
        self.assertIn("Baseline warming up", body)
        self.assertIn("Example CPU @ 2.80GHz", body)

    def test_rounded_mean_of_identical_samples_does_not_hide_results(self):
        self.run_data["Summaries"][0].update(
            MinimumMilliseconds=0.1, MaximumMilliseconds=0.1,
            MedianMilliseconds=0.1, MeanMilliseconds=math.nextafter(0.1, 1))
        self.assertIn("0.10 ms", self.render())

    def test_unknown_verdict_cannot_become_a_headline(self):
        self.gate["Assessments"][0]["Verdict"] = "@review"
        body = self.render()
        self.assertNotIn("@review", body)
        self.assertIn("Regression analysis unavailable", body)

    def test_markup_from_reports_and_metadata_is_never_published(self):
        raw = "](https://invalid.example/) @review\n</details><img src=x> | `"
        for name in ("REGRESSION_REPORT.md", "RUNTIME_COMPARISON.md"):
            (self.results / name).write_text(raw, encoding="utf-8")
        self.run_data.update(OperatingSystem=raw, Processor=raw, Methodology=raw, DotNetSdkVersion=raw)
        self.run_data["Summaries"][0]["Version"] = raw
        self.gate["ReferenceVersionChanges"] = [raw]
        body = self.render()
        for token in ("@review", "invalid.example", "<img"):
            self.assertNotIn(token, body)
        self.assertEqual(body.count("</details>"), 3)

    def test_oversized_result_does_not_produce_a_comment(self):
        self.run_data["Methodology"] = "x" * 2_000_001
        self.render(report=False)

    def test_stale_measurements_do_not_produce_a_comment(self):
        self.run_data["RunId"] = "122"
        self.render(report=False)

    def test_duplicates_cannot_displace_a_framework(self):
        self.run_data["Summaries"][1] = self.run_data["Summaries"][0]
        self.render(report=False)

    def test_nonfinite_values_are_rejected(self):
        self.run_data["Summaries"][0]["MedianMilliseconds"] = float("inf")
        self.render(report=False)

    def test_numeric_cells_do_not_accept_strings(self):
        self.run_data["Summaries"][0]["MeanMilliseconds"] = "1|@review"
        self.render(report=False)


if __name__ == "__main__":
    unittest.main()
