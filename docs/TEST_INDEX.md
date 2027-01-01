# Check test UIDs without starting the test application

The 4.2.0 packages of `NextUnit` and `NextUnit.Generator` include a .NET 10 command-line tool.
Index generation is off by default. Enabling it embeds a compact constant in the managed registry.
A separate export step creates a JSON file. No build target runs the tool automatically.

Use this when a developer, editor or AI needs to check a UID repeatedly. Use
[regular discovery](GETTING_STARTED.md#discover-tests-and-rerun-a-single-case) for display names,
source locations and individual runtime data rows.

## Export once from a trusted build

Only build a [trusted project](https://learn.microsoft.com/visualstudio/msbuild/msbuild-security-best-practices).
Run `export` only on its trusted managed DLL. The exporter reads metadata with
[PEReader](https://learn.microsoft.com/dotnet/api/system.reflection.portableexecutable.pereader).
Passing untrusted assemblies to this API is unsafe. For Native AOT, keep the managed build output
that precedes native publishing. A native executable cannot supply this metadata.

Run the following in PowerShell 7 in a single-target test project with one project file.
The MSBuild properties identify the tool from the restored package and the managed assembly.

```powershell
dotnet build -c Release -p:NextUnitGenerateTestIndex=true
if ($LASTEXITCODE) { throw "Build failed" }
$info = dotnet msbuild -p:Configuration=Release -getProperty:NextUnitTestIndexTool,TargetPath
if ($LASTEXITCODE) { throw "Path lookup failed" }
$paths = ($info | ConvertFrom-Json).Properties
$tool = $paths.NextUnitTestIndexTool
$dll = $paths.TargetPath
$index = "$dll.$([guid]::NewGuid()).json"
dotnet $tool export $dll $index
if ($LASTEXITCODE) { throw "Export failed" }
```

To keep generating the metadata, set `<NextUnitGenerateTestIndex>true</NextUnitGenerateTestIndex>`
in a project property group. Export to a **new** path after each build. Keep the DLL, tool and
index in trusted storage. The assembly SHA-256 detects a stale pairing. It cannot authenticate a
modified index. The index contains type and method names and any public
[`[KeyedData]` labels](GETTING_STARTED.md#independent-data-by-key) embedded in UIDs.
It omits other argument values, display names, skip reasons, source locations and runtime data rows.
Treat the index as project metadata.

## List or find

Use the paths from the export step. These commands read only the index and the DLL bytes for
the digest. They do not load the test assembly, enumerate providers or fall back to running tests.

```powershell
$listing = dotnet $tool list $dll $index
if ($LASTEXITCODE) { throw "Cannot read the index" }
($listing | ConvertFrom-Json).entries

$answer = dotnet $tool find $dll $index 'Shop.Tests.CheckoutTests.Discount[1]'
if ($LASTEXITCODE) { throw "Cannot check the UID" }
$answer | ConvertFrom-Json
```

A successful command exits with 0. Check `resolution` before acting on a `find` result.

| Resolution | Meaning |
| --- | --- |
| `known` | The exact, case-sensitive static UID exists. The result includes `explicit` and `skipped`. |
| `absent` | No matching UID exists in this static-only registry. |
| `runtimeRequired` | At least one dynamic source remains. Use trusted runtime discovery to check the UID. |

One index covers only the generated registry in the supplied DLL. It does not include other test
assemblies. A match says nothing about filters, dependencies, a test's outcome or permission to run it.
Treat any nonzero exit as a lookup error. Invalid arguments return 2. Missing, stale, oversized
or malformed inputs and output path conflicts return 1. An error never means `absent`.

## Check replay safety during discovery

Development builds after 4.2.0 can save selection metadata alongside the standard MTP
`--list-tests json` output. Use this on a trusted project when you need actual row UIDs
or the static index returns `runtimeRequired`. Discovery loads the test assembly and can
run setup hooks and eager data providers. It does not run the test bodies.

```powershell
$path = Join-Path $PWD ("selection-" + [guid]::NewGuid() + ".json")
$run = @('run', '--no-build', '--', '--progress', 'off', '--no-ansi')
$listing = dotnet @run --list-tests json --nextunit-list-json $path
if ($LASTEXITCODE) { throw "Discovery failed" }
$metadata = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
if ($metadata.schema -ne 1) { throw "Unknown selection schema" }
$metadata.tests | Select-Object uid, selection, replayable, runtimeRequired
```

Build first. Give each assembly and invocation a new file in an existing directory,
separate from the path for `--nextunit-json`.
Keep the two outputs together. Match `tests` by exact, case-sensitive `uid` within that
invocation. Do not infer a key from brackets or match by display name or array position.
The additional file contains `schema` (1), `sharedDiagnostics` and `tests`. It omits
arguments, display names, skip reasons and source paths. Public UIDs include public keys.

| `selection` | What to do |
| --- | --- |
| `test` or `keyed` | If `replayable` is true, pass `uid` as a single argument to `--nextunit-replay`. |
| `position` | `positionDependent` is true. Rediscover and verify the data order before selecting a position. |
| `deferredGroup` | `runtimeRequired` is true. Rows appear only during execution. The UID selects the group. |
| `unavailable` | Check the registration. There is no usable single-test replay target. |

Statically skipped cases have `skipped: true` and `replayable: false`. Discovery does not evaluate
[skip conditions](GETTING_STARTED.md#skip-on-a-condition). Duplicate or
invalid UIDs fail the export. Discard the file on a nonzero exit. A true `replayable`
flag describes this discovery. Keep the same filters, including `--explicit` when needed.
The runner still validates the UID, filters and current data on replay.
To require every selected entry in one run, pass each distinct replayable UID to
[`--nextunit-replay-batch`](GETTING_STARTED.md#replay-all-selected-tests-together).
See [positional UID safety](GETTING_STARTED.md#positional-uid-safety).

## JSON schema 1

An export contains `schema`, `artifactSha256` and `entries`. Both query commands return
`schema`, `known` (the expanded static count) and `dynamic` (the number of unresolved markers).
The `list` response includes the compact entries. For example, this is one possible listing.

```json
{
  "schema": 1,
  "known": 2,
  "dynamic": 1,
  "entries": [
    { "kind": "case", "key": "Suite.Check[0]", "repeat": 2, "explicit": false, "skipped": false },
    { "kind": "member", "key": "Suite.FromData", "repeat": 0, "explicit": false, "skipped": false }
  ]
}
```

For a `case`, `repeat: 0` means the key is the full UID. A positive count adds `#0` through
`#(count - 1)` in canonical decimal form. Here the IDs are `Suite.Check[0]#0` and `Suite.Check[0]#1`.
Even `[Repeat(1)]` has a `#0` suffix. An overload can provide a separate unrepeated UID with the same base.

The other kinds are `member`, `class` and `combined`. Each marks a source requiring discovery.
They carry method-level flags and a zero repeat field. Identical markers share one entry, so
`dynamic` cannot predict the number of rows. Flags on individual rows can differ.

The v1 tool accepts up to 4 MiB each for the embedded constant and the JSON, 50,000 entries,
50,000 expanded static cases and 4,096 UTF-16 code units per base key. These limits apply
only to the index. Normal test execution keeps its existing expansion rules.
