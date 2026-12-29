# Test run reports

This feature is available in development builds after 4.2.0. It requires the NextUnit
Microsoft.Testing.Platform runner. Build the test project and run it from its directory.

```sh
dotnet run --no-build -- --nextunit-json failures.json
```

Choose a **new** file in an existing, trusted directory for each test application and run.
The path is relative to the test process's working directory unless absolute. The runner
normally publishes at session close and reports write errors as session failures.
Listing tests does not create a report. Use a different path per session, including
host retries that start another session. The runner serializes to a temporary file and
uses a new sibling `.lock` file during publication to exclude other NextUnit writers.
Leave room for this suffix. The file name including its extension is limited to 250 UTF-8
bytes (250 UTF-16 code units on Windows). The file system can impose tighter limits.

Choose a private local directory. On Windows the files inherit directory permissions.
Keep other writers out of that directory. After a process crash, use a fresh path in
case a claim or temporary file remains. Read only after exit and reject malformed files.

On cancellation the runner tries to save an incomplete snapshot before returning control
to the host. Cancellation takes precedence over write errors. A later normal session close
still reports a failed write. The first cancelled request
can end reporting before concurrent work or teardown finishes. No file is guaranteed
if discovery or startup failed, execution never began or the host stopped the process.

## Read the HTML report

To review the results in a browser, write a self-contained HTML file. You can request
HTML and JSON together, or use either option alone.

```sh
dotnet run --no-build -- --nextunit-html run.html --nextunit-json run.json
```

Open `run.html` after the test process exits. The summary distinguishes passing,
failing, empty, fully skipped and interrupted runs. It also flags discovery, setup and teardown failures.
Failures show the message, declaration location if available and selection guidance.
HTML uses one-based line numbers for editors. Expand the passed and skipped results
to see their IDs and timing when available.

The page needs no scripts or network access. Like JSON, it can include private failure
messages. The page shows the first 1,000 failures and errors and, separately, up to 1,000
passed or skipped results in reporting order. Counts include results beyond those limits.
For passed and skipped tests, UIDs longer than 4,096 UTF-16 code units are omitted in full.

Both file paths must pass validation before the run starts. After validation the runner
attempts both formats even if writing one fails. Check the exit code for runner errors
such as a write failure or an unmet minimum test count.

## Share a report

Set `NEXTUNIT_SHARED_DIAGNOSTICS=1` before starting the test process to omit custom
messages, exception types and locations from these reports. JSON sets `exceptionType`
to null, replaces `message` with a notice and omits `location`. A placeholder exception
shown by the platform carries no original type or stack trace. Selection UIDs and public
keys remain visible in both formats. Check the [scope of shared diagnostics](GETTING_STARTED.md#shared-diagnostics)
before distributing any output.

The [GitHub Actions example](CI_CD_INTEGRATION.md#share-only-json-and-html) checks for
`"sharedDiagnostics": true` in JSON and a `nextunit-shared-diagnostics` HTML meta tag with
`content="true"`. Treat missing or false markers as private. When you request **both** formats
in shared mode, NextUnit also writes a random `reportPairId` in JSON and the same value in the
`nextunit-report-pair` HTML meta tag. The check uses it to reject files from different runs.
These markers do not authenticate the files or inspect the contents of public identifiers.

Inspect a local copy in a private environment before handing off the files.

1. Check `resultUid` and `uid` in JSON. Open the HTML offline and check the names and row keys
   for passing and skipped tests too. Replace sensitive names or keys in the tests and rerun.
2. Search **both** files for the runner's host name, user name, workspace and home paths
   (including escaped separators), internal project names and any known private test values.
   Check the original runner's values, which may differ from your local machine.
3. Share only the reviewed `run.json` and `run.html`. Leave out TRX (including `computerName`,
   `storage` and `codeBase`), console and build logs, attachments and the rest of `TestResults`.

## Read a failure

Read the file even when the test command fails. Always check the process exit status too.
The following is an example of schema 1.

```json
{
  "schema": 1,
  "sharedDiagnostics": false,
  "completed": true,
  "sessionFailed": false,
  "summary": { "total": 1, "passed": 0, "skipped": 0, "failed": 1, "errors": 0, "omittedFailures": 0 },
  "failures": [
    {
      "outcome": "failed",
      "resultUid": "Cart.Verify:Cart.Rows[key-small]",
      "uid": "Cart.Verify:Cart.Rows[key-small]",
      "selection": "keyed",
      "replayable": true,
      "positionDependent": false,
      "exceptionType": "NextUnit.AssertionFailedException",
      "message": "Expected: 1; Actual: 2",
      "truncated": false,
      "location": { "file": "Calc.cs", "lineStart": 7 },
      "durationMs": 0.8
    }
  ]
}
```

- Validate `schema` and ignore unknown fields. `completed` is false when startup,
  execution or teardown did not finish normally. A completed request may still have few, failing
  or no tests. If the host sends a run after a startup error, `startupFailure` identifies
  `discovery` or `setup`. A discovery failure can have zero test results.
  `sessionFailed` reports a teardown error. It is null if the teardown outcome was unknown.
- The summary counts final results up to publication, including synthetic errors.
  `failed` counts assertion failures and `errors` counts other errors. A retry is part of a single result.
  The first 1,000 failures and errors are retained in reporting order. Check `omittedFailures`
  before assuming the list is exhaustive. Parallel runs can change the order.
- `exceptionType` names the exception reported to MTP, including a safe replacement when
  an exception cannot be formatted. `message` is limited to 4,096 UTF-16 code units,
  with `truncated` indicating any cut here.
  `durationMs` is present for timed results. When available, `location` gives the project-relative
  file and zero-based line of the test declaration, which may differ from the failing statement.
- Invalid UTF-16 is replaced with U+FFFD. An invalid selector cannot be replayed. Do not
  construct a selector by parsing a result ID or the message.
- Messages can contain user data. The report omits separate output, stack trace and artifact
  fields, but exception messages can contain any of these. Protect the file like a test log.

## Choose what to rerun

`resultUid` identifies the reported result. Use **`uid`** for selection. Pass it as a single process
argument, never as shell code. `positionDependent` indicates a positional selector.

| `selection` | `replayable` | How to proceed |
| --- | --- | --- |
| `test` | true | Use `--nextunit-replay` with the plain test UID. |
| `keyed` | true | Use `--nextunit-replay` with the public row key in its UID. |
| `position` | false | Rediscover and confirm the input before using `--filter-uid` with `--nextunit-allow-positional`. |
| `deferredGroup` | false | `--filter-uid` selects the entire group. Its individual rows cannot be selected. |
| `unavailable` | false | No usable selector. `uid` is null, for example for synthetic teardown errors. |

```sh
dotnet run --no-build -- --nextunit-replay 'Cart.Verify:Cart.Rows[key-small]' --minimum-expected-tests 1
```

`replayable` describes the kind of selector. A changed build, key, filter or prerequisite can still
prevent a run. Check the exit code and the executed test count. See
[stable row keys](GETTING_STARTED.md#replay-a-stable-row-after-reordering-data) for selection details.

For multiple replayable failures from the same test app, use
[`--nextunit-replay-batch`](GETTING_STARTED.md#replay-all-selected-tests-together).
Check `omittedFailures` before building a batch from a report. It must be zero to cover every
failure. A runtime skip makes the batch fail with `completed: false` and `sessionFailed: true`
when the session closes normally.

## Replay a failure from JSON

[The Python sample](../samples/replay-failure.py) needs only Python 3.9+ and the .NET CLI.
Use it with a trusted build and a report from that project. First run the tests with
`--nextunit-json` and a new output path. Check the original exit code and keep the file from
that run. Rebuild the test project after editing. From the original working directory
(usually the test project), pass the test DLL and the report to the sample. Adjust the paths as needed:

```shell
python ../../samples/replay-failure.py bin/Release/net10.0/Tests.dll failures.json
```

For several failures, choose a zero-based `--index` from that specific file. The sample rejects
incomplete reports, omitted failures and unsafe selectors. It passes one UID as a process argument,
uses a fresh report for verification, and succeeds only on a clean exit with exactly one passing test.
Run the full suite before merging. A successful replay cannot verify other inputs or detect a reused key.
