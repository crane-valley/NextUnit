"""Check a fresh report pair from a trusted test job before archiving it."""

import json
from pathlib import Path
import sys


def valid(directory):
    report = directory / "run.json"
    page = directory / "run.html"
    if directory.is_symlink() or any(path.is_symlink() or not path.is_file() for path in (report, page)):
        return False

    data = json.loads(report.read_text(encoding="utf-8"))
    if (type(data["schema"]) is not int or data["schema"] != 1 or data["sharedDiagnostics"] is not True
            or data["completed"] is not True or data["sessionFailed"] is not False or "startupFailure" in data):
        return False

    counts = data["summary"]
    if any(type(counts[key]) is not int or counts[key] < 0
           for key in ("total", "passed", "skipped", "failed", "errors", "omittedFailures")):
        return False
    failures = data["failures"]
    failed = counts["failed"] + counts["errors"]
    if (counts["total"] == 0 or counts["total"] != counts["passed"] + counts["skipped"] + failed
            or not isinstance(failures, list) or len(failures) + counts["omittedFailures"] != failed):
        return False
    if any("location" in row or row["exceptionType"] is not None
           or row["message"] != "Details omitted by NextUnit.SharedDiagnostics." for row in failures):
        return False

    html = page.read_text(encoding="utf-8")
    marker = '<meta name="nextunit-shared-diagnostics" content="true">'
    head, end, body = html.partition("</head>")
    return bool(end) and marker in head and body.rstrip().endswith("</main></body></html>")


if __name__ == "__main__":
    try:
        verified = len(sys.argv) == 2 and valid(Path(sys.argv[1]))
    except (OSError, ValueError, KeyError, TypeError, RecursionError):
        verified = False
    if not verified:
        sys.exit("Missing, incomplete or non-shared NextUnit reports. Skipping upload.")
