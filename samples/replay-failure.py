"""Replay one failure from a trusted NextUnit report against a freshly built test assembly."""

import argparse
import json
from pathlib import Path
import subprocess
import tempfile


def read_completed(path):
    data = json.loads(path.read_text(encoding="utf-8"))
    if (not isinstance(data, dict) or type(data.get("schema")) is not int or data["schema"] != 1
            or data.get("completed") is not True
            or data.get("sessionFailed") is not False or "startupFailure" in data):
        raise SystemExit("Missing, unsupported or incomplete NextUnit result.")
    counts = data.get("summary")
    failures = data.get("failures")
    fields = ("total", "passed", "skipped", "failed", "errors", "omittedFailures")
    if (not isinstance(counts, dict) or not isinstance(failures, list)
            or any(type(counts.get(k)) is not int or counts[k] < 0 for k in fields)
            or any(not isinstance(f, dict) for f in failures)
            or counts["omittedFailures"] != 0
            or counts["failed"] + counts["errors"] != len(failures)
            or counts["total"] != counts["passed"] + counts["skipped"] + len(failures)):
        raise SystemExit("Incomplete failure list or inconsistent counts.")
    return counts, failures


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("assembly", type=Path)
    parser.add_argument("report", type=Path)
    parser.add_argument("--index", type=int, help="zero-based index in failures (required for multiple failures)")
    args = parser.parse_args()
    _, failures = read_completed(args.report)
    if args.index is None and len(failures) != 1:
        raise SystemExit("Expected one failure. For multiple failures, select one with --index.")
    index = args.index if args.index is not None else 0
    if not 0 <= index < len(failures):
        raise SystemExit("Failure index out of range.")
    row = failures[index]
    uid = row.get("uid")
    if (row.get("replayable") is not True or row.get("positionDependent") is not False
            or row.get("selection") not in ("test", "keyed")
            or not isinstance(uid, str) or not uid.strip() or uid != row.get("resultUid")
            or uid.startswith(("-", "@")) or not uid.isprintable()):
        raise SystemExit("Unsafe selection. Rediscover the input or rerun the enclosing suite.")

    with tempfile.TemporaryDirectory() as temp:
        report = Path(temp) / "replay.json"
        run = subprocess.run([
            "dotnet", args.assembly.resolve(strict=True), "--nextunit-replay", uid,
            "--minimum-expected-tests", "1", "--nextunit-json", report,
        ])
        if run.returncode != 0:
            raise SystemExit("Replay failed. Check the test and the runner diagnostics.")
        if not report.is_file():
            raise SystemExit("Replay exited successfully without writing the requested JSON report.")
        counts, failures = read_completed(report)
        if counts["total"] != 1 or counts["passed"] != 1 or failures:
            raise SystemExit("The selected test did not pass exactly once.")


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, RecursionError):
        raise SystemExit("Check the assembly path, .NET installation and UTF-8 JSON reports.") from None
