"""Check one trusted test run in a directory that was empty before the run."""

import json
from pathlib import Path
import re
import sys


def unique_fields(fields):
    obj = dict(fields)
    if len(obj) != len(fields):
        raise ValueError("Duplicate JSON field.")
    return obj


def shared_failure(row):
    fields = {"outcome", "resultUid", "uid", "selection", "replayable", "positionDependent",
              "exceptionType", "message", "truncated"}
    return (isinstance(row, dict) and row.keys() - {"durationMs"} == fields
            and row["outcome"] in ("failed", "error") and isinstance(row["resultUid"], str)
            and (row["uid"] is None or isinstance(row["uid"], str))
            and row["selection"] in ("test", "keyed", "position", "deferredGroup", "unavailable")
            and type(row["replayable"]) is bool and type(row["positionDependent"]) is bool
            and row["exceptionType"] is None and row["truncated"] is False
            and row["message"] == "Details omitted by NextUnit.SharedDiagnostics."
            and ("durationMs" not in row or (type(row["durationMs"]) in (int, float)
                                            and 0 <= row["durationMs"] <= sys.float_info.max)))


def valid(directory):
    report = directory / "run.json"
    page = directory / "run.html"
    if directory.is_symlink() or any(path.is_symlink() or not path.is_file() for path in (report, page)):
        return False

    # An upload check must opt into new fields even when readers can ignore them.
    data = json.loads(report.read_text(encoding="utf-8"), object_pairs_hook=unique_fields)
    fields = {"schema", "sharedDiagnostics", "reportPairId", "completed", "sessionFailed", "summary", "failures"}
    if (not isinstance(data, dict) or data.keys() != fields
            or type(data["schema"]) is not int or data["schema"] != 1 or data["sharedDiagnostics"] is not True
            or data["completed"] is not True or data["sessionFailed"] is not False
            or not isinstance(data["reportPairId"], str)
            or not re.fullmatch("[0-9a-f]{32}", data["reportPairId"])):
        return False

    counts = data["summary"]
    expected = {"total", "passed", "skipped", "failed", "errors", "omittedFailures"}
    if (not isinstance(counts, dict) or counts.keys() != expected
            or any(type(value) is not int or value < 0 for value in counts.values())):
        return False
    failures = data["failures"]
    failed = counts["failed"] + counts["errors"]
    if (counts["total"] == 0 or counts["total"] != counts["passed"] + counts["skipped"] + failed
            or not isinstance(failures, list) or len(failures) + counts["omittedFailures"] != failed
            or not all(shared_failure(row) for row in failures)
            or sum(row["outcome"] == "failed" for row in failures) > counts["failed"]
            or sum(row["outcome"] == "error" for row in failures) > counts["errors"]):
        return False

    # Match the writer's exact opening tags. Comments and body text cannot supply a missing marker.
    html = page.read_text(encoding="utf-8")
    verdict = "Tests failed" if failed else "Tests passed" if counts["passed"] else "All tests skipped"
    head, end, body = html.partition("</head>")
    prefix = f"""<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="nextunit-shared-diagnostics" content="true">
  <meta name="nextunit-report-pair" content="{data['reportPairId']}">
  <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>{verdict} · NextUnit</title>
  <style>
"""
    return (head.startswith(prefix) and head.endswith("  </style>\n")
            and "<" not in head[len(prefix):].removesuffix("  </style>\n")
            and bool(end) and body.startswith("\n<body><main>\n") and "</head>" not in body.lower()
            and body.rstrip().endswith("</main></body></html>"))


if __name__ == "__main__":
    try:
        verified = len(sys.argv) == 2 and sys.argv[1].strip() and valid(Path(sys.argv[1]))
    except (OSError, ValueError, TypeError, OverflowError, RecursionError):
        verified = False
    if not verified:
        sys.exit("Missing, incomplete or non-shared NextUnit reports. Skipping upload.")
