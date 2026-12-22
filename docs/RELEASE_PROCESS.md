# NuGet Package Release Process

This document describes the complete process for releasing a new version of NextUnit NuGet packages.
This guide is designed to be read by both humans and Copilot agents to ensure consistent and complete releases.

## Overview

NextUnit consists of seven NuGet packages:

- **NextUnit** (meta-package) - Core, Platform, generator, analyzers, and test project build assets
- **NextUnit.Core** - Core attributes, assertions, execution engine
- **NextUnit.Generator** - Source generator for test discovery
- **NextUnit.TestAdapter** - VSTest adapter for Visual Studio Test Explorer
- **NextUnit.Platform** - Microsoft.Testing.Platform integration
- **NextUnit.AspNetCore** - ASP.NET Core integration testing support
- **NextUnit.Templates** - `dotnet new nextunit` project template

All packages share the same version number and are released together.

## Package files and dependencies

CI and the release workflow run `.github/scripts/verify-package-contract.py` on local packages.
The default `net10.0` template resolves seven packages. Three come from this repository
(`NextUnit`, `NextUnit.Core`, `NextUnit.Platform`). The other four are `Microsoft.Testing.Platform`,
its `MSBuild` package, `Microsoft.Testing.Extensions.TrxReport` and its `Abstractions` package.
The generated project must restore the same local package bytes that the build produced.

When adding a dependency or shipping a new file, review the affected package and update
`DEPENDENCIES`, `DEFAULT_PACKAGES` or `payload` in the script as appropriate. Explain the
consumer impact in the PR. Version-only updates use `Directory.Packages.props`.
Run `python3 .github/scripts/test-release-gates.py` to check the failure cases.
The contract covers the seven unsigned local `.nupkg` files and the ordinary template restore.
It checks dependency target frameworks, asset inclusion and exclusion, and shared framework references.
The existing vulnerability, symbol package and published signature checks run separately.

## Pre-Release Checklist

Before starting the release process:

- [ ] All tests pass locally (`dotnet test` on test projects)
- [ ] All CI/CD checks pass on the main branch
- [ ] CHANGELOG.md has been updated with release notes for the new version
- [ ] For the first release with TRX support, replace the pending release notice in
      [TRX reports](CI_CD_INTEGRATION.md#trx-reports) with the first supported version.
- [ ] Any new features have been documented in relevant documentation files

## Version Update Checklist

When releasing a new version (e.g., updating from 1.6.0 to 1.6.1), the following files **MUST** be updated:

`README.md`, `docs/GETTING_STARTED.md`, and the three migration guides each say once, near the top,
that the documentation on `main` describes NextUnit as it stands there while pinning the latest
release, and that an earlier version is reachable through its git tag. That sentence is what makes
this checklist exhaustive: a release PR bumps the pinned literals named below and stops, instead of
rereading each document for prose that describes something the release does not contain.

### Core Version Files

1. **Directory.Build.props**
   - Location: `/Directory.Build.props`
   - Update: `<Version>X.Y.Z</Version>` in the Shared Package Metadata section
   - Example: `<Version>1.6.1</Version>`

2. **Directory.Packages.props**
   - Location: `/Directory.Packages.props`
   - Update: `<NextUnitVersion>X.Y.Z</NextUnitVersion>` in the opening `PropertyGroup`
   - Example: `<NextUnitVersion>1.6.1</NextUnitVersion>`
   - This one property feeds every in-repo `PackageVersion` for a NextUnit package
     (`NextUnit`, `NextUnit.Core`, `NextUnit.Generator`, `NextUnit.TestAdapter`,
     `NextUnit.Platform`, `NextUnit.AspNetCore`), each of which reads `$(NextUnitVersion)` rather
     than carrying its own literal, so the six cannot drift apart.
   - `NextUnit.Templates` is deliberately absent. Central package management describes packages this
     repository *consumes*, and nothing here references the template package; it takes its version
     from `Directory.Build.props` like every other package.

### Template Content Files

1. **src/NextUnit.Templates/templates/NextUnit-CSharp/Company.TestProject1.csproj.template**
   - Location: `/src/NextUnit.Templates/templates/NextUnit-CSharp/Company.TestProject1.csproj.template`
   - Change only the `Version` attribute on the `NextUnit` reference conditioned on
     `'$(ManagePackageVersionsCentrally)' != 'true'`. Keep both conditions intact.
   - The second reference takes its version from the consumer's `Directory.Packages.props`
     when central management is enabled. Adding a version to that branch causes NU1008.
   - The `.template` extension keeps the file off every repository-wide `*.csproj` sweep; the
     template engine renames it on creation. Without it, GitHub's automatic dependency submission
     would try to restore the project against nuget.org before the new version is published.
   - The `template-smoke` job in `.github/workflows/dotnet.yml` compares this literal against
     `Directory.Build.props` and fails the build when they diverge, so a forgotten bump surfaces on
     the release PR. The same job runs generated projects with and without central management.

### Analyzer Release Files

There are two independent pairs, one per diagnostic-producing project:

1. **src/NextUnit.Analyzers/AnalyzerReleases.Shipped.md** and
   **src/NextUnit.Analyzers/AnalyzerReleases.Unshipped.md**, holding the `NU00xx` analyzer rules
2. **src/NextUnit.Generator/AnalyzerReleases.Shipped.md** and
   **src/NextUnit.Generator/AnalyzerReleases.Unshipped.md**, holding the `NEXTUNIT0xx` generator
   rules

Handle each pair on its own:

- Move every rule listed in that project's `AnalyzerReleases.Unshipped.md` into a new
  `## Release X.Y.Z` section at the end of the same project's `AnalyzerReleases.Shipped.md`, then
  reset the unshipped file to its empty state, the single line `; No unshipped rule changes.`
- Skip a pair whose unshipped file lists no rules, which is the case for a release that adds no
  diagnostics to that project. Note that the empty state is not a zero-byte file but that single
  marker line, so test for rule entries rather than for emptiness.
- The two ledgers advance independently, and neither tracks the other: the analyzer side has
  sections for `1.9.0`, `1.16.0`, and `1.19.0`, the generator side for `1.0.0`, `1.9.0`, `1.10.0`,
  and `1.11.0`.
- These files record which release first shipped each diagnostic, so leaving a rule unshipped
  after publishing it loses that provenance permanently. `RS2008` is satisfied by an entry in
  either file and therefore does not catch the omission; the build stays green either way.
- Added to this checklist during the 1.19.0 release, the first release to add rules since PR #171
  introduced the analyzer pair and PR #182 the generator pair, and so the first time the promotion
  was needed. Only the analyzer pair had rules to promote in that cycle.

### Public API Release Files

Six projects track their public surface for the Roslyn public API analyzers, and each owns a
`PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt` pair:

- `src/NextUnit.Core/`
- `src/NextUnit.Platform/`
- `src/NextUnit.TestAdapter/`
- `src/NextUnit.AspNetCore/`
- `src/NextUnit.Analyzers/`
- `src/NextUnit.Generator/`

Promote these pairs in the release PR, alongside the version bump. Unlike the PackageSmoke fallback
bump under Post-Release, the step needs nothing published first: it records what this release is
about to ship, so doing it here keeps the shipped baseline and the released package in step.

Handle each pair on its own:

- Move every entry from that project's `PublicAPI.Unshipped.txt` into its `PublicAPI.Shipped.txt`,
  then leave the unshipped file at its empty state, the single line `#nullable enable`. As with the
  analyzer ledgers, test for entries below that header rather than for an empty file.
- Merge each entry into its sorted position rather than appending at the end. All six shipped files
  are ordered by `StringComparer.InvariantCulture`, which is not ordinal order: the comparer sorts
  `,` ahead of `)`, so `NextUnit.RetryAttribute.RetryAttribute(int count, int delayMs) -> void`
  precedes its `(int count)` overload. `NextUnit.Core` and `NextUnit.TestAdapter` both depend on that
  distinction today. Existing shipped lines never move, so an added API reaches
  `PublicAPI.Shipped.txt` as a pure insertion.
- An unshipped line carrying the `*REMOVED*` prefix names an API that was deleted. Delete the
  matching line from `PublicAPI.Shipped.txt` and drop the `*REMOVED*` line with it, rather than
  appending either one.
- Skip a pair whose unshipped file holds only the header, which is the case for a release that
  changes no public API in that project. Skip the step entirely when all six are in that state.

The repository carries no sorter, so check the order after editing. Run this under PowerShell 7,
whose collation is ICU; Windows PowerShell 5.1 collates through NLS and reports the overloads above
as out of order:

```powershell
foreach ($file in Get-ChildItem src -Recurse -Filter PublicAPI.Shipped.txt) {
    $lines = @([System.IO.File]::ReadAllLines($file.FullName) | Where-Object { $_ -ne '#nullable enable' })
    $sorted = [System.Collections.Generic.List[string]]::new([string[]]$lines)
    $sorted.Sort([StringComparer]::InvariantCulture)
    if (($sorted -join "`n") -ne ($lines -join "`n")) { "OUT OF ORDER: $($file.FullName)" }
}
```

`RS0016` is satisfied by an entry in either file, so the build stays green whether or not the
promotion happens, and nothing else flags the omission. What the promotion buys is the distinction
the two files exist to draw: `PublicAPI.Shipped.txt` is the record of what has been published, so an
API left unshipped loses the release that first carried it, and a later deletion reads in review as
withdrawing an API that never shipped.

Added to this checklist after PR #217, the first promotion these files ever saw. PR #171 created them
after the 1.16.0 release, seeded with the surface that version had already published. The 1.17.0 and
1.18.0 cycles added no public API, so their unshipped files were header-only and correctly left
alone; the 1.19.0 cycle then added 75 entries, which shipped in 1.19.0 and sat unshipped through
1.19.1 until PR #217 moved them. Only `NextUnit.Core` (59) and `NextUnit.Analyzers` (16) had anything
to promote, and neither listed a `*REMOVED*` entry.

### Documentation Files

1. **README.md**
   - Location: `/README.md`
   - Update: `<PackageReference Include="NextUnit" Version="X.Y.Z" />` in the Project Configuration
     snippet under Quick Start. That snippet is the only version literal in the file; the NuGet
     badge resolves the published version on its own and needs no edit.

2. **NUGET_README.md**
   - Location: `/NUGET_README.md`
   - Update: `<PackageReference Include="NextUnit" Version="X.Y.Z" />` in the Quick Start section
   - Update GitHub links under `/blob/vX.Y.Z/` and `/tree/vX.Y.Z` to the same release tag. All
     seven packages include this file as `README.md`. Keep repository links in the root
     `README.md` relative so they follow the checked-out revision.

3. **CHANGELOG.md**
   - Location: `/CHANGELOG.md`
   - Add new version section above the previous version
   - Format:

     ```markdown
     ## [X.Y.Z] - YYYY-MM-DD

     ### Added/Changed/Fixed/Removed
     - Description of changes
     ```

4. **PLANS.md**
   - Location: `/PLANS.md`
   - Update: `**Current version**: X.Y.Z (stable)` in the Current state section
   - This one line is the whole release-time edit. The Completed summary table below it
     (`| Version | Shipped capability |`) groups releases into coarse ranges such as `1.15.x`, so it
     gains a row only when a release ships a capability worth summarizing, not once per version.
     Releases #169, #175, and #184 each changed the Current version line and nothing else in this file.

### User Documentation

1. **docs/GETTING_STARTED.md**
   - Location: `/docs/GETTING_STARTED.md`
   - Update: `<PackageReference Include="NextUnit" Version="X.Y.Z" />` in examples

2. **docs/MIGRATION_FROM_XUNIT.md**
   - Location: `/docs/MIGRATION_FROM_XUNIT.md`
   - Update: `<PackageReference Include="NextUnit" Version="X.Y.Z" />` in examples

3. **docs/MIGRATION_FROM_NUNIT.md**
   - Location: `/docs/MIGRATION_FROM_NUNIT.md`
   - Update: `<PackageReference Include="NextUnit" Version="X.Y.Z" />` in the "After" project file

4. **docs/MIGRATION_FROM_MSTEST.md**
   - Location: `/docs/MIGRATION_FROM_MSTEST.md`
   - Update: `<PackageReference Include="NextUnit" Version="X.Y.Z" />` in the "After" project file

5. **samples/ClassLibrary.Sample.Tests/README.md**
   - Location: `/samples/ClassLibrary.Sample.Tests/README.md`
   - Update: `<PackageReference Include="NextUnit" Version="X.Y.Z" />` in the standalone-project snippet
   - Easy to miss because the sample itself resolves versions through `Directory.Packages.props`;
     only this one snippet is pinned. Releases #169, #175, and #184 all bumped it.

`docs/PERFORMANCE.md` is deliberately absent from this list. It once carried a
`**NextUnit Version**: X.Y.Z` line, but PR #152 removed it in favor of a per-framework Version
column in the comparison table, so there is no release-time marker left to bump. Releases #169, #175,
and #184 did not touch the file. See Tools and Benchmarks below for the versions it does record.

### Tools and Benchmarks

Nothing under `tools/speed-comparison/` requires a release-time update.

`tools/speed-comparison/UnifiedTests/UnifiedTests.csproj` reaches NextUnit through `ProjectReference`,
not `PackageReference`, so the comparison always measures the current checkout. This is deliberate:
the project carries the guardrail comment "Benchmark the current checkout instead of a stale published
package." Repointing it at a published package would reintroduce the stale measurements that PR #154
was written to eliminate.

Because the benchmark tracks the checkout rather than a release, its outputs are versioned by the run
that produced them:

- The comparison table in `docs/PERFORMANCE.md` records its provenance as a checkout - for example,
  "PR #160 checkout (1.15.1 assembly)" - alongside the SDK and runtime versions used.
- Raw results live in `tools/speed-comparison/results/`.
- Refreshes run through `.github/workflows/speed-comparison.yml` (manual `workflow_dispatch`, the
  scheduled weekly run, or a PR touching the benchmark paths), which uploads the measurements as
  workflow artifacts.

Refresh the numbers when the methodology or the competitor set changes, not once per release.

## Release Process Steps

### 1. Prepare Release Branch

```bash
# Create a new branch for the release
git checkout -b release/vX.Y.Z main
```

### 2. Update All Version References

Follow the Version Update Checklist above and update all twelve version-reference files
(two core version files, one template content file, four documentation files,
five user documentation files), plus each analyzer release ledger pair whose
`AnalyzerReleases.Unshipped.md` lists any rules and each public API pair whose
`PublicAPI.Unshipped.txt` lists any entries.

**Automation Tip for Copilot Agents:**
You can use the `edit` tool to make multiple updates in parallel for efficiency.

### 3. Update CHANGELOG.md

Add a new section for the release with:

- Version number and date
- Category sections (Added/Changed/Fixed/Removed) as appropriate
- Clear description of all changes
- Any breaking changes should be highlighted
- Migration notes if applicable

### 4. Verify Changes

```bash
# Check all modified files
git status

# Review the diff
git diff

# Inspect added version references, including changes already staged
git diff HEAD --unified=0 | grep -E '^\+.*[0-9]+\.[0-9]+\.[0-9]+'
```

### 5. Build and Test

```bash
# Build all projects
dotnet build NextUnit.slnx --configuration Release

# Run tests
dotnet test --solution NextUnit.slnx --configuration Release --no-restore

# Verify package builds
dotnet pack src/NextUnit.Core/NextUnit.Core.csproj -c Release -o ./artifacts
dotnet pack src/NextUnit.Generator/NextUnit.Generator.csproj -c Release -o ./artifacts
dotnet pack src/NextUnit.Platform/NextUnit.Platform.csproj -c Release -o ./artifacts
dotnet pack src/NextUnit.TestAdapter/NextUnit.TestAdapter.csproj -c Release -o ./artifacts
dotnet pack src/NextUnit.AspNetCore/NextUnit.AspNetCore.csproj -c Release -o ./artifacts
dotnet pack src/NextUnit/NextUnit.csproj -c Release -o ./artifacts
dotnet pack src/NextUnit.Templates/NextUnit.Templates.csproj -c Release -o ./artifacts
```

### 6. Commit and Create PR

```bash
git add .
git commit -m "Release vX.Y.Z"
git push origin release/vX.Y.Z

# Create PR to main branch
# PR title: "Release vX.Y.Z"
# PR description: Copy the CHANGELOG entry for this version
```

### 7. Merge PR

After PR approval, merge to main branch.

### 8. Create GitHub Release (Automated Publishing)

Creating a release on GitHub automatically triggers the NuGet package publishing via GitHub Actions (`.github/workflows/release.yml`):

1. Go to: <https://github.com/crane-valley/NextUnit/releases/new>
2. Click "Choose a tag" and create a new tag: `vX.Y.Z`
3. Release title: `NextUnit vX.Y.Z`
4. Description: Copy the CHANGELOG entry for this version
5. Publish release

**What happens automatically:**

The workflow (`.github/workflows/release.yml`) runs four jobs in sequence. The split exists so that no
repository or package code ever executes in a job that can mint an OIDC token and exchange it for a
nuget.org publishing credential.

1. `build` - selects an exact .NET 10 SDK, generates temporary NuGet lock files for the solution,
   records a digest of the resolved graphs including package content hashes, and audits the restored
   dependencies. It builds and packs eleven release files (seven `.nupkg` plus four `.snupkg`),
   verifies the file set and package source metadata against the checkout, then seals a SHA-256 manifest
   as a job output and uploads the packages as an artifact. No OIDC permission.
2. `smoke` - requires the same SDK and lock graph digest before building and testing. It verifies the
   artifact against the sealed manifest, then checks both PackageSmoke projects, VSTest, and the template
   against the downloaded packages. Full audits of the solution and consumer assets block publishing on
   scan errors, expired exceptions, or findings outside the allowlist. No OIDC permission.
3. `publish` - the only job that can mint an OIDC token, and the only one that never runs repository or
   package code: no checkout, no `setup-dotnet`, only a SHA-pinned artifact download and `NuGet/login`.
   It re-verifies the manifest and rejects any existing version, including unlisted versions.
   Core and Generator go first. The job waits for Core to be downloadable before pushing Platform,
   TestAdapter and AspNetCore, waits for Platform before pushing NextUnit, and waits for NextUnit
   before pushing Templates. The four symbol packages go last. The three download checks share
   a deadline 45 minutes after the push step starts. The step stops after 55 minutes to stay inside
   the [one-hour credential lifetime](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing).
   Indexing can outlast that budget. A timeout stops publication and requires the partial publish runbook.
4. `verify-published` - checks exact downloads and the NuGet registration `listed` flag separately.
   Once all seven packages are downloadable and listed, it checks each package's repository
   signature and nuspec ID, version, repository URL, and commit. Both verification modes resolve the
   commit from the requested version tag. FULL also requires the checkout to match that commit.
   Metadata checks alone cannot prove a reproducible build. Consumer smokes use an empty cache. No
   OIDC permission. Its body lives in `.github/workflows/verify-published.yml`, which `release.yml`
   calls; that workflow also takes a manual dispatch, so the checks can be run again on their own. See
   [Re-running the verification](#re-running-the-verification).

The signature check in `verify-published` is split across two tools, because no single one answers
both questions. `dotnet nuget verify <file> --all` decides validity - signature integrity,
certificate trust, timestamps - and its exit status is that verdict; its output is printed for the log
and never parsed. `tools/NextUnit.ReleaseVerify`, built by the job and invoked once per package as
`verify-repository-signature --package <file> --expected-service-index <url>`, then reads the
package's `.signature.p7s` CMS blob structurally and asserts what the text does not state: that the
signature is a repository signature, by the commitment-type-indication attribute
(`1.2.840.113549.1.9.16.2.16`) naming proof-of-receipt on the primary signer or on exactly one
countersigner of an author signature, and that its `nuget-v3-service-index-url` attribute
(`1.3.6.1.4.1.311.84.2.1.1.1`) carries exactly one IA5String value equal to the expected service
index. The tool evaluates no trust and reaches no network; it exits 1 with a `::error::` line naming
what it observed, and 2 if it was invoked wrong, so a bad workflow edit cannot read as a bad package.
Its rules come from the NuGet package signature specification and are covered by
`tests/NextUnit.ReleaseVerify.Tests` against the real 3.0.0 signature blob plus synthesized
negatives, so they are exercised by every pull request rather than only by a release.

The `publish` job targets the `release` GitHub environment. The release pauses for a deployment
approval before any credential is minted only once that environment has been created with a required
reviewer, as described under
[One-time release setup](#one-time-release-setup-required-before-the-first-release). Until that
one-time setup is done, GitHub auto-creates the `release` environment unprotected on first use and
publish proceeds with no approval.

No manual API key or `dotnet nuget push` command is needed. If the run goes red at or after the
`publish` job, do not re-run it and do not unlist anything before reading the
[Partial Publish Runbook](#partial-publish-runbook). The verification is the one part that can be run
again on its own, without re-running the release.

#### Re-running the verification

The verification body lives in its own workflow, `.github/workflows/verify-published.yml`, which
`release.yml` calls as its fourth job. The same workflow accepts a manual dispatch, so the checks can
be repeated for a version that is already published:

```bash
gh workflow run verify-published.yml --ref main -f version=X.Y.Z
```

The dispatch is main-only and version-checked. It fails before any network call unless the version
matches the same allowlist the release applies to the tag, and unless the run was started from the
default branch, because `tools/NextUnit.ReleaseVerify` and the smoke projects it builds come from the
checked-out ref.

What a dispatched run does and does not settle:

- It changes nothing outside the runner. It receives no repository or organization secret, its
  automatic `GITHUB_TOKEN` is scoped to `contents: read`, and it has no `id-token` permission, so it
  writes nothing to GitHub or to nuget.org and leaves only a job log and a run summary. Dispatching
  it is always safe.
- A green run settles the signature, nuspec, and template checks for the version it names, and the
  minimal consumer path. It does not settle the consumer surface: a dispatch runs in REDUCED mode,
  described below, so
  [Step 3](#step-3-before-keeping-a-release-from-a-red-run-get-the-verification-evidence) of the
  Partial Publish Runbook asks for one more thing.
- A red run is an input to a human investigation and nothing more. The runbook's rule is unchanged:
  no automated signal authorizes unlisting or any other destructive action.
- It assumes the version is already published. Unlike the release-driven call, a dispatched run
  treats a package that is still unlisted after the polling budget as a hard failure, so dispatching
  is not a way to wait for a publish to land.

##### The two consumer smoke modes

The clean-cache consumer smoke runs one of two surfaces, chosen by the event that called the
workflow and by nothing else:

- **FULL**, on the release-driven call. That call runs at the released commit, so the smoke sources
  checked out beside the published package are the ones it was built from. The step passes
  `-p:NextUnitPackageSmokeFullSurface=true`, which defines `NEXTUNIT_LOCAL_PACKAGE` and compiles the
  whole project, and it requires 8 executed tests from `NextUnit.PackageSmoke` and 1 from
  `NextUnit.AspNetCore.PackageSmoke`. FULL means the in-repo JIT run surface and no more: test
  discovery and the Native AOT publish of the smoke projects are outside this workflow in both
  modes, and pull request CI covers them against the locally packed package.
- **REDUCED**, on a manual dispatch. That run uses the default branch's tip against whatever version
  an operator named, and the two need not describe the same code, so the only test known to compile
  is the one outside the `#if NEXTUNIT_LOCAL_PACKAGE` guard. The floors are 1 and 1.

A caller arriving on any other event type fails the run in its first step, so a new entry point is a
deliberate edit rather than a silent downgrade. FULL is bound tighter still: the call has to come
from this repository's `release.yml`, and the version verified has to be the tag being published.
Deciding the mode by comparing the version against
the repository's own, or by diffing the smoke sources against the tag, was rejected: those answer a
question about content, and the question here is which commit the checkout came from.

Every run announces its mode to the job summary and the log before the first network call:

```text
## Consumer smoke mode for 3.0.0

- Mode: `REDUCED` -- the minimal consumer path, 1 test.
- Caller event: `workflow_dispatch`.
- Minimum expected tests: NextUnit.PackageSmoke 1, NextUnit.AspNetCore.PackageSmoke 1.
```

Read that block first. It is written before polling, so it exists even on a run that dies in
polling, in the signature checks, or in the verifier, and it is the record of which surface a green
run actually exercised.

##### The manual FULL equivalent

A dispatch cannot produce FULL evidence, because nothing in a dispatched run establishes that the
checked-out smoke sources belong to the published package. Produce it by hand from the release tag
instead. `NUGET_PACKAGES` has to be an empty directory, recreated even when a previous attempt for
this version already ran: NuGet serves a package from the global packages folder without consulting
any source, so anything left there can hide what was actually published.

```bash
version=X.Y.Z
git worktree add /tmp/nextunit-v$version "v$version"
cd /tmp/nextunit-v$version
export NUGET_PACKAGES=/tmp/nextunit-v$version-packages
rm -rf "$NUGET_PACKAGES"
mkdir -p "$NUGET_PACKAGES"

dotnet restore tests/NextUnit.PackageSmoke/NextUnit.PackageSmoke.csproj \
  --source https://api.nuget.org/v3/index.json --no-http-cache \
  -p:UseLocalNextUnitPackage=true
dotnet run --project tests/NextUnit.PackageSmoke/NextUnit.PackageSmoke.csproj \
  --configuration Release --no-restore \
  -p:UseLocalNextUnitPackage=true -- --minimum-expected-tests 8

dotnet restore tests/NextUnit.AspNetCore.PackageSmoke/NextUnit.AspNetCore.PackageSmoke.csproj \
  --source https://api.nuget.org/v3/index.json --no-http-cache \
  -p:UseLocalNextUnitPackage=true
dotnet run --project tests/NextUnit.AspNetCore.PackageSmoke/NextUnit.AspNetCore.PackageSmoke.csproj \
  --configuration Release --no-restore \
  -p:UseLocalNextUnitPackage=true -- --minimum-expected-tests 1

cat "$NUGET_PACKAGES/nextunit/$version/.nupkg.metadata"
cd -
git worktree remove /tmp/nextunit-v$version
```

`-p:UseLocalNextUnitPackage=true` is what makes this the full surface. At the release tag it pins the
reference to that tag's `$(NextUnitVersion)`, which is the version being verified, and it defines
`NEXTUNIT_LOCAL_PACKAGE`. There is no local feed in this shell, so with nuget.org as the only source
the package is the published one; the `.nupkg.metadata` printed at the end proves it, and its
`source` must read `https://api.nuget.org/v3/index.json`. Both runs must report the floors above as
executed, not merely pass.

#### One-time release setup (required before the first release)

Two setup items live outside this repository and must be handled once, before the first release:

1. **Create the `release` GitHub environment with a required reviewer.** Without it there is no
   approval gate: GitHub auto-creates the environment unprotected the first time the `publish` job
   references it, and the release publishes with no pause. Configure the intended `v*`
   deployment-tag policy on the same environment.
2. **Pin the nuget.org Trusted Publishing policy** to repository `crane-valley/NextUnit`, workflow
   `release.yml`, and environment `release`, matching the workflow's `environment:` value. The
   environment field is optional on nuget.org, so adding `environment: release` does not by itself
   break an existing policy that pins no environment; pinning it is recommended hardening that binds
   the credential to this one environment. A policy pinned to a different environment fails
   `NuGet/login` closed.

### 9. Verify Release

- [ ] NuGet packages are visible at <https://www.nuget.org/packages/NextUnit/>
- [ ] GitHub release is created
- [ ] Documentation on main branch shows correct version
- [ ] Badge on README.md shows correct version

## Partial Publish Runbook

The release workflow publishes the seven primary packages in one attempt, from a single sealed
artifact. There is no resume path. The duplicate gate in the `publish` job is stateless and always
fails closed, so any re-run after a version reached nuget.org stops before pushing anything and points
here.

Read this runbook when the `publish` job fails, when it is cancelled, when the duplicate gate blocks a
run, or when `verify-published` goes red on a green publish.

### The principle

No automated signal authorizes a destructive action or a safe-to-retry conclusion. Job colors, log
lines, flat-container queries, and the duplicate gate itself are inputs to a human investigation, never
decisions.

The workflow's log lines are named for exactly what they prove:

- `ATTEMPTING: <id> <version>` means the push started. Its outcome is unknown unless a logged response
  proves non-acceptance (400, 401, 403, 413). A 409 proves the version exists and is never an
  exclusion.
- `PUSHED: <id> <version>` means accepted by the server. Validation on nuget.org is asynchronous and can
  still reject the package afterwards.
- `ATTEMPTING-SYMBOLS:` and `PUSHED-SYMBOLS:` carry the same meanings for symbol packages. They are the
  only record a symbol push leaves, because `.snupkg` files never appear in flat-container queries.

Symbol completeness is deliberately outside the no-mixed-release guarantee. Symbols are pushed in a
second phase that starts only after every primary package has been accepted, so a symbol failure can
never leave the primary set partial. A missing or rejected `.snupkg` on its own never burns a release:
keep the release and fix symbols forward in the next one.

### Step 1: Find out what actually exists

Wait out asynchronous validation, which takes about an hour. Indexing is usually under 15 minutes but
can take considerably longer. Then inspect the version in the nuget.org owner UI, which shows
validation status and listing decisions. Exact-version downloads can still succeed for unlisted packages.

Use the logs from every attempt (GitHub keeps per-attempt logs) and the job outcomes as hints for where
to look, and for nothing more than that.

### Step 2: Decide on what exists, not on which signal fired

**The full release exists and is healthy** - all seven primary packages validated, no defect confirmed.
Keep it and unlist nothing. Then investigate why a workflow signaled anyway: an accidental re-run, an
out-of-band publish, or a transient verification failure.

**Still validating, or otherwise indeterminate after the wait.** Take no destructive action. Keep
waiting, or contact nuget.org support, which is their own guidance once validation exceeds an hour.
Revisit this decision only once all seven primary packages are in a determinate state. Symbol state is
outside this judgment and may stay unobservable.

**Anything of this version exists but the release is determinately incomplete, or a defect is
confirmed** - including a defect confirmed later on a release whose jobs were all green. Burn the
version:

1. Unlist each existing package through the owner UI. No API key is needed; the workflow's
   trusted-publishing credential is short-lived and already gone.
2. Deprecate each one as "critical bugs", with a note pointing at the replacement version.
3. Mark the GitHub release as failed or partial, keeping the tag.
4. Bump the patch version and cut a new release.

Two nuget.org properties this process cannot change: deprecation surfaces on the website and in
`dotnet list package --deprecated` rather than as automatic restore warnings, and unlisted packages
stay resolvable by exact version and by some floating version patterns.

**Nothing of this version exists.** No registry cleanup is needed. Re-run the same workflow run only
when the failure was purely environmental - a 401 or 403 from auth or policy, for instance - and its
fix touched no repository content. Any failure whose fix needs a new commit, such as a 400 or 413 that
is inherent to the artifact, instead requires marking the release failed, bumping the patch version,
and cutting a new release, because a re-run reuses the same `GITHUB_SHA`.

### Step 3: Before keeping a release from a red run, get the verification evidence

Keeping a release that came out of a failed or cancelled run is conditional on the same evidence a
green release-driven run produces: the `verify-published` signature, nuspec, template, and
clean-cache consumer checks having completed for that version. Producing it takes two steps, because
a dispatch cannot produce all of it.

1. Dispatch the verification. This is the automated part, and it covers the signature, nuspec, and
   template checks:

   ```bash
   gh workflow run verify-published.yml --ref main -f version=X.Y.Z
   ```

2. Perform the [manual FULL equivalent](#the-manual-full-equivalent) for the same version. A
   dispatched run is REDUCED: its one executed test is real evidence that the minimal consumer path
   works against the published package, and it is not evidence about the rest of the surface, which
   is what this step supplies. It is unnecessary only when the release-driven `verify-published` run
   already went green for this version, since that run is FULL.

Performing the whole set by hand stays the fallback for when the dispatch cannot run at all. Either
way the evidence must exist before the keep decision is final, and
[Re-running the verification](#re-running-the-verification) states what a dispatched run may and may
not conclude.

A red `verify-published` job on a green `publish` job is an investigate-first signal, not an unlist
trigger. It can also go red on index lag beyond its 20-minute budget, on network errors, on CLI output
drift, or on a transient restore failure. Unlist only after a dispatched re-run confirms an actual
defect in content, signature, nuspec, or the completeness of the published set.

This procedure has no enumerated state machine on purpose. Verify registry reality first; every action
follows from what exists.

### Worked example: 3.0.0, 2026-08-22

3.0.0 is the worked example of the CLI output drift cause named above, and of this runbook reaching a
keep decision without any registry change.

The release [run](https://github.com/crane-valley/NextUnit/actions/runs/32533636306) built, smoked,
and published green, and `verify-published` then went red on the first package with
`repository signature does not name https://api.nuget.org/v3/index.json`. That assertion was a `grep`
over `dotnet nuget verify --all` output, and the .NET 10 SDK prints a report that names no service
index at all, so the check could not have passed on any package. `verify-published` was introduced
after 2.0.0 and 3.0.0 was its first execution, which is why the drift surfaced only here.

Step 1 found registry reality intact: all seven primary package IDs list 3.0.0 in the flat container.
Because the step failed on the first package, `set -e` ended the job before the clean-cache consumer
smoke and the template smoke ran at all, so Step 3's evidence was produced by hand:

- Signature and nuspec, all seven packages. The published `.nupkg` files were downloaded from the
  flat container and run through the repaired step body on Ubuntu 24.04 with the .NET 10 SDK; all
  seven passed. The old step body, run against the same packages, still stops at the first one with
  the message above. Recorded in the pull request that replaced those greps with
  `tools/NextUnit.ReleaseVerify`.
- Clean-cache consumer smoke. First performed in #249, which restored both PackageSmoke projects at
  3.0.0 from an empty `NUGET_PACKAGES` against nuget.org and ran each to 1/1 passing tests. That is
  the REDUCED surface: the check passed no surface switch, so `NextUnit.PackageSmoke` compiled one
  of its eight tests. The [manual FULL equivalent](#the-manual-full-equivalent) was then run from a
  scratch worktree of `v3.0.0` (`a17689b`) with a fresh empty packages folder and nuget.org as the
  only source: `NextUnit.PackageSmoke` executed 8 of 8 passing and `NextUnit.AspNetCore.PackageSmoke`
  1 of 1, and the resolved `NextUnit` 3.0.0 in that folder recorded
  `"source": "https://api.nuget.org/v3/index.json"`. That run is the consumer evidence the keep
  decision rests on.
- Template smoke. `NextUnit.Templates` 3.0.0 was installed from nuget.org into a scratch
  `DOTNET_CLI_HOME`, `dotnet new nextunit` created a project from it, and that project restored,
  built, and ran its example test. Recorded in the same pull request.

Outcome: the release is complete and sound. Nothing was unlisted or deprecated, because the defect
was in how the release verified itself and not in anything published.

3.0.0 is also where the re-run path from #256 was first exercised, once it existed:
[run 32552727121](https://github.com/crane-valley/NextUnit/actions/runs/32552727121) dispatched
`verify-published.yml` for this version. Signature and nuspec verification passed for all seven
packages; that pass was the first end-to-end run of the structural verifier from #250 against a
published set. The run then went red in the clean-cache consumer smoke, where `NextUnit.PackageSmoke`
executed 1 test against a floor of 2. The cause was the workflow's own: it passed no surface switch,
so all but one test stayed behind `#if NEXTUNIT_LOCAL_PACKAGE`, and the floor of 2 was the first
thing to notice. That is a second defect in the verification rather than in 3.0.0 -- the manual FULL
equivalent above ran the same published package to 8 of 8 -- and
[the two consumer smoke modes](#the-two-consumer-smoke-modes) are the fix, shipped in #258.

The second dispatch closed the incident.
[Run 32556606482](https://github.com/crane-valley/NextUnit/actions/runs/32556606482) ran the fixed
workflow against 3.0.0 and went green end to end in REDUCED mode: signature, nuspec, template smoke,
and the minimal consumer path. Together with the manual FULL equivalent above, which #258 records
against the `v3.0.0` tag, it completes the Step 3 evidence, so the keep decision for 3.0.0 is final
under the rule that same pull request documents.

## Post-Release

1. Announce the release (if applicable):
   - GitHub Discussions
   - Twitter/Social Media
   - Discord/Slack channels

2. Monitor for issues:
   - Watch for GitHub issues related to the new release
   - Check NuGet download stats
   - Monitor CI/CD for any failures

### Bump the PackageSmoke Fallback Version

The two package smoke projects consume NextUnit as a published package rather than a project
reference:

- `tests/NextUnit.PackageSmoke/NextUnit.PackageSmoke.csproj`
- `tests/NextUnit.AspNetCore.PackageSmoke/NextUnit.AspNetCore.PackageSmoke.csproj`

Each resolves its version through two conditional properties:

```xml
<NextUnitPackageSmokeVersion Condition="'$(UseLocalNextUnitPackage)' == 'true'">$(NextUnitVersion)</NextUnitPackageSmokeVersion>
<NextUnitPackageSmokeVersion Condition="'$(NextUnitPackageSmokeVersion)' == ''">X.Y.Z</NextUnitPackageSmokeVersion>
```

The second line is the fallback, and it must name a version that is already on nuget.org. GitHub's
automatic dependency submission restores these projects without the local package feed, so a fallback
pointing at an unpublished version breaks that job.

This bump belongs in its own chore PR after the release, never in the release PR, because the version
has to be live on nuget.org first. Recent examples: #211, #216, #227, #249, #270.

#### 1. Wait for nuget.org to index the new version

Checking the two packages the smoke projects name directly is not enough. `NextUnit` depends on
`NextUnit.Core` and `NextUnit.Platform` at the same version, and `NextUnit.AspNetCore` depends on
`NextUnit.Core`, so the restore still fails while any of those four is unindexed, and the indexes do
not all become visible at the same moment. The loop below covers all seven published packages, which
also confirms the release itself completed. The remaining three are a release check rather than a
restore blocker, for different reasons: `NextUnit.Generator` is bundled into `NextUnit` as an
analyzer asset instead of being declared as a dependency, `NextUnit.TestAdapter` is an ordinary
package that the smoke projects simply do not reference, and `NextUnit.Templates` carries no
dependencies at all.

Save this as a script and run it rather than pasting it into an interactive shell, where the closing
`test` would end your session:

```bash
set -e
version=X.Y.Z
missing=0
for pkg in nextunit nextunit.core nextunit.generator nextunit.testadapter nextunit.platform nextunit.aspnetcore nextunit.templates; do
  if curl -sf "https://api.nuget.org/v3-flatcontainer/$pkg/index.json" | grep -q "\"$version\""; then
    echo "ok      $pkg"
  else
    echo "MISSING $pkg"
    missing=1
  fi
done
test "$missing" -eq 0
```

Indexing lags the GitHub release by several minutes. Do not open the bump PR until every line reads
`ok`; the closing `test` makes the script exit non-zero if any package is still missing, so a partial
result cannot pass unnoticed.

#### 2. Update the fallback in both projects

Set the fallback line to the released version in both csproj files. Nothing else changes.

#### 3. Verify with a direct build of both smoke projects

```bash
dotnet build tests/NextUnit.PackageSmoke/NextUnit.PackageSmoke.csproj --configuration Release
dotnet build tests/NextUnit.AspNetCore.PackageSmoke/NextUnit.AspNetCore.PackageSmoke.csproj --configuration Release
```

Both must finish with 0 warnings and 0 errors.

Do not substitute a solution build or the package smoke jobs here, because neither one compiles the
line you changed:

- Neither smoke project is a member of `NextUnit.slnx`, so `dotnet build NextUnit.slnx` never touches
  them.
- Every smoke invocation in `.github/workflows/dotnet.yml` and `.github/workflows/release.yml` passes
  `-p:UseLocalNextUnitPackage=true`, which selects the first condition and bypasses the fallback.

One checked-in job does reach the fallback. `check-dependency-vulnerabilities.ps1` names both smoke
projects as scan targets without pinning `UseLocalNextUnitPackage`, so its plain `dotnet restore`
resolves them through the fallback line: on every pull request in the `Security Scan` job of
`.github/workflows/dotnet.yml`, and again in the nightly `Vulnerability Scan`. A fallback naming a
version nuget.org does not serve usually fails that restore before the merge. Usually, not always:
that job restores the shared `~/.nuget/packages` cache, which can serve the version without a
nuget.org round trip. It also restores and lists packages without building either project, so the
direct build above stays the only check that the changed line compiles.

**Cold cache caveat**: the builds above prove the fallback line compiles, not that nuget.org actually
serves the version. A warm cache satisfies them on its own, and deleting a package directory or two
does not help because the cached transitive dependencies still cover the restore. Three separate
caches have to be bypassed at once - the global packages folder, the HTTP cache, and any extra feed
configured in NuGet.config - so restore explicitly against nuget.org before building:

Run this as a script too:

```bash
set -e
version=X.Y.Z
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
for proj in tests/NextUnit.PackageSmoke/NextUnit.PackageSmoke.csproj \
            tests/NextUnit.AspNetCore.PackageSmoke/NextUnit.AspNetCore.PackageSmoke.csproj; do
  test "$(dotnet msbuild "$proj" -getProperty:NextUnitPackageSmokeVersion | tr -d '\r')" = "$version"
  NUGET_PACKAGES=$tmp dotnet restore "$proj" \
    --source https://api.nuget.org/v3/index.json --no-http-cache
  NUGET_PACKAGES=$tmp dotnet build "$proj" --configuration Release --no-restore
done
```

The `-getProperty` assertion is what makes this a check on the new version. Without it, a csproj you
forgot to bump would quietly restore its old fallback and the script would still pass. The `tr -d
'\r'` guards the comparison against a CRLF line ending, which some Windows shells leave on the
captured value. `set -e` then
stops on the first failing project, so one bad fallback cannot be masked by the other succeeding, and
the `trap` still runs on that early exit so the throwaway package directory is removed either way.

`--source` overrides the configured feeds, `--no-http-cache` stops NuGet from replaying a previously
downloaded response, and `NUGET_PACKAGES` relocates the extracted packages. If this passes, the
version is genuinely public.

## Version Numbering Guidelines

NextUnit follows [Semantic Versioning](https://semver.org/):

- **Major (X.0.0)**: Breaking changes, incompatible API changes
- **Minor (1.X.0)**: New features, backward-compatible additions
- **Patch (1.6.X)**: Bug fixes, backward-compatible fixes

Examples:

- `1.6.0` → `1.6.1`: Bug fixes, configuration changes (PATCH)
- `1.6.0` → `1.7.0`: New assertions, new features (MINOR)
- `1.6.0` → `2.0.0`: Breaking API changes (MAJOR)

### Behavioral Breaks That Require a MAJOR

An API break is not the only kind of break, and not every behavior change is one. The question is
whether a suite that was CORRECT on the previous release stops being correct: code that built and
worked, tests that passed for the right reason, ids that resolved. Cut a major release when any of
these hold:

1. **A public API is removed, or a shipped signature changes.** A `*REMOVED*` line in any
   `PublicAPI.Unshipped.txt`, a changed signature on an already shipped member, a new required
   member on a shipped public interface with no default implementation, or a new abstract member on
   a shipped public abstract class, which every existing subclass must now implement. Sealing a
   shipped public type that consumers could derive from belongs here as well.
2. **A test that was green on the previous release now fails, or reaches a different verdict.** A
   changed assertion outcome, or a hook that stops running, under a suite that was already doing
   what its author intended.
3. **Test case ids move for tests that were already running correctly.** Filters, snapshot
   baselines, and IDE test state all key on the id, so a suite that selected a named subset before
   now selects something else.
4. **A new Error-severity diagnostic matches code that both built AND ran correctly before.** A rule
   that can only fire on code which already failed at run time is not this trigger.
5. **A test that was running correctly stops being discovered or run.** A suite that quietly loses
   test cases still reports green while covering less than it did, so a shrinking run set is a break
   even though nothing turns red. Cases that start appearing are the MINOR case below; cases that
   stop appearing are this trigger.

Everything else stays below major. MINOR covers additive public API; an Error diagnostic that can
only match code which already failed at run time, or which only a feature introduced in the same
release can produce; a fix that makes a silently ignored declaration take effect, such as test cases
that start appearing or a hook that starts running, as long as every id the already-running tests
reported still resolves; and a new Warning-severity rule. Every fix in
that silently-ignored group MUST be named in the version's "Upgrading from X" callout together with
the command or filter a reader runs to find the affected tests, because such a fix does move case
counts and adds ids, and a reader cannot audit what the callout does not name. Name new Warning rules
there as well, because `TreatWarningsAsErrors` or an `.editorconfig` promotion turns one into a
build failure downstream. PATCH is a fix that changes no public API, moves no test case id, and
flips no verdict for a suite that was already correct.

#### How to decide

1. Check the public API surface first. A `*REMOVED*` line in any `PublicAPI.Unshipped.txt`, a changed
   signature on an already shipped member, or a new interface member with no default implementation,
   is an incompatible API change and is a major on its own, whatever the other triggers say.
2. List every diagnostic the release adds or re-severities. One at Error is trigger 4 only if code
   that compiled and ran correctly can trip it. A rule that only replaces a failure the same code
   already hit at run time, and a rule that can only match a feature the same release introduces,
   are both MINOR.
3. Ask whether any id in a passing suite changes, and whether those tests were running correctly. A
   new `#n` suffix, an added row, or a renamed case is trigger 3 when the test was already correct.
   Ids that move because a declaration the framework used to ignore now takes effect are MINOR only
   while every id those tests already reported still resolves: new ids appearing beside them is the
   MINOR case, and goes in the callout with its audit command. An id that a correct test reported
   and that no longer exists is trigger 3, and a major.
4. Ask what a suite that was green and correct on the previous version runs afterward, and what it
   decides. A different verdict on the same test is trigger 2; a test that no longer shows up in the
   run at all is trigger 5, and comparing discovered case counts across the two versions is how you
   see it.
5. If any trigger fired, cut a major, record which one in the CHANGELOG's "Upgrading from X" callout
   for that version, and state `MAJOR-JUSTIFICATION: <which trigger>` in the release PR body. That
   callout is where the release PR states which trigger applied and what the reader has to fix, so a
   major without one is incomplete. If no trigger fired, the release is MINOR or PATCH, and the
   cadence rule below decides whether to cut it now at all.

3.0.0 and 4.0.0 are the behavioral precedents, and each records the judgment made at the time;
"Release cadence" below re-reads 4.0.0 against the triggers as they now stand. 3.0.0 was
a major because its new Error diagnostics -- `NU0022` and `NEXTUNIT013` through `NEXTUNIT016` --
could fail a build that compiled on 2.0.0, and
because lifecycle declarations on a base test class started taking effect, so suites ran setup they
used to skip. 4.0.0, the release after it, was re-versioned from 3.1.0, on the judgment at the time that
`NEXTUNIT017` can fail a compiling build, `[Repeat]` on a data source test now multiplies its cases and moves
their ids, and session and class setup semantics changed. "Release cadence" below re-reads that call against
the narrowed triggers and finds `NEXTUNIT017` is MINOR, so the major stands on the other two, not on it.
2.0.0 remains the API-break precedent: it made the
`NextUnit.Internal` execution and expansion types `internal` and removed two `Assert.Throws`
overloads.

The triggers are illustrative, not an exhaustive specification: a change none of them names is still
a break if it can turn a working suite red. The "Upgrading from X" callout is where the release PR
states the judgment it made, and Codex and Copilot review of that PR is the check on it.

### Release cadence

Version numbering says what a release is called. Cadence says whether to cut one at all. Cut a
release only when one of these holds:

- At least 30 days have passed since the previous release.
- A fix unblocks users: a security issue, data loss, or a wrong result in a shipped version. Wrong
  results include both directions -- a green-to-red regression, and a false green such as a failing
  assertion that now passes or tests that silently stop executing. Ship the fix as a PATCH or MINOR
  of the shipped line. If the only correct fix trips a trigger above, because it has to change
  shipped public API for instance, the release is still a MAJOR: the exception waives the 30-day
  bar, never a trigger.

Anything else waits. Breaking changes in particular wait in `PLANS.md` under "Queued for the next
major version" and ship together, so that one major carries the whole batch instead of one major
carrying each change as it lands. Expect at most one MAJOR every six months or so, unless the owner
decides otherwise for a specific release.

Queued breaking work does not sit on `main` while it waits. `main` stays releasable as a MINOR or
PATCH at any moment, so a breaking change either keeps its PR open and rebased or lands on a `next`
integration branch, and merges to `main` only inside the major release window.

The release PR body records the judgment in two tokens:

- `RELEASE-CADENCE-EXCEPTION: <reason>` -- required whenever the release meets neither bar above,
  naming the reason it ships anyway.
- `MAJOR-JUSTIFICATION: <which trigger>` -- required on every MAJOR bump, naming the trigger from
  "Behavioral Breaks That Require a MAJOR" that fired.

An urgent fix inside the 30-day window still carries `RELEASE-CADENCE-EXCEPTION` in the release PR
body; the token states the urgent reason, it does not mean the release is irregular.

Both tokens are checked by the major-bump guard in PR validation once the `ci/major-bump-guard` PR
lands; until then they are a convention the release PR author and its reviewers uphold.

This rule exists because of what preceded it. 2.0.0 shipped on 2026-08-12, and 3.0.0 and 4.0.0 both
on 2026-08-22: three major releases in ten days, the last two on the same day. Read against the
triggers as they now stand, 4.0.0 keeps its number on two of its changes. A run whose filter selects
no tests stopped invoking its `[After(LifecycleScope.Session)]` hooks, and those hooks did run on
3.0.0 for a suite that was doing nothing wrong. Honoring `[Repeat]` on a data source test also
retired the unsuffixed id that such a case previously reported, so an id a correct test resolved
stopped existing, which is trigger 3 even though the fix itself corrected a silently dropped count.
`NEXTUNIT017` is the MINOR one: it reports a hook shape that has never run in any version, so no
code that built and ran correctly can trip it. The classification therefore held, and what actually
went wrong was cadence. Three majors in ten days made each of those changes a separate upgrade for
consumers, where the rule above would have batched them into one release. The numbers stand: 2.0.0,
3.0.0, and 4.0.0 are tagged and released, nothing is renamed, and the sections above still describe
what each of them broke. What changes is the rule applied from here on.

## Package Configuration Notes

Only the analyzer and source-generator packages use
`DevelopmentDependency=true`:

- `/src/NextUnit.Analyzers/NextUnit.Analyzers.csproj`
- `/src/NextUnit.Generator/NextUnit.Generator.csproj`

Runtime packages, including `NextUnit.Platform`, must remain normal package
dependencies so their compile and runtime assets reach consuming test projects.

## Troubleshooting

### Issue: Version mismatch warnings during build

**Solution**: Ensure `<NextUnitVersion>` in `Directory.Packages.props` matches `<Version>` in
`Directory.Build.props`. The six NextUnit `PackageVersion` items all read that property, so a
mismatch between the two files is the only way they can disagree.

### Issue: NuGet push fails with "package already exists"

**Solution**: You cannot replace an existing package version. Increment the version number and try again.

The release workflow's duplicate gate catches this before any push, and fails closed on purpose. Do not
re-run the workflow to get past it: follow the [Partial Publish Runbook](#partial-publish-runbook),
which starts by establishing what is actually on nuget.org.

### Issue: Tests fail after version update

**Solution**: The version update itself shouldn't affect tests.
Investigate what other changes were made. Revert to previous version if needed.

## For Copilot Agents

When asked to prepare a NuGet release:

1. **Understand the version increment**: Ask the user or infer from the changes (patch/minor/major)
2. **Use the checklist**: Update all twelve version-reference files/locations listed above, promote
   each analyzer release ledger pair whose unshipped file lists any rules, and promote each public
   API pair whose unshipped file lists any entries
3. **Maintain consistency**: Keep the active pins in sync and preserve historical versions.
4. **Update dates**: Use the release date for the new changelog entry.
5. **Verify completeness**: Run the check below, then review the changelog and any ledger updates separately.

### Verify active version references

Run from the repository root after editing the version files. Supply the previous and intended
versions as strings. This checks eleven active pins. Review the twelfth file, `CHANGELOG.md`,
separately because it must retain historical versions.

```bash
old_version=OLD_VERSION
new_version=NEW_VERSION
python3 - "$old_version" "$new_version" <<'PY'
from pathlib import Path
import re
import sys
import xml.etree.ElementTree as ET

old, new = sys.argv[1:]
number = r"(?:0|[1-9][0-9]*)"
version = rf"{number}[.]{number}[.]{number}(?:-(?:alpha|beta|rc|preview)(?:[.]{number})?)?"
if old == new or not all(re.fullmatch(version, v) for v in (old, new)):
    sys.exit("Set old_version and new_version to distinct release versions.")

template = "src/NextUnit.Templates/templates/NextUnit-CSharp/Company.TestProject1.csproj.template"
refs = ET.parse(template).findall(".//PackageReference[@Include='NextUnit']")
central = "'$(ManagePackageVersionsCentrally)'"
if len(refs) != 2 or {ref.get("Condition"): ref.get("Version") for ref in refs} != {
    f"{central} != 'true'": new,
    f"{central} == 'true'": None,
}:
    sys.exit(f"{template}: check both conditions and pin only the non-central reference to {new}")

pins = {
    "Directory.Build.props": r"<Version>([^<]+)</Version>",
    "Directory.Packages.props": r"<NextUnitVersion>([^<]+)</NextUnitVersion>",
    "PLANS.md": r"[*][*]Current version[*][*]: (\S+)",
}
for path in (
    "README.md", "NUGET_README.md", "docs/GETTING_STARTED.md",
    "docs/MIGRATION_FROM_XUNIT.md", "docs/MIGRATION_FROM_NUNIT.md",
    "docs/MIGRATION_FROM_MSTEST.md", "samples/ClassLibrary.Sample.Tests/README.md",
):
    pins[path] = r'<PackageReference\b(?=[^>]*\bInclude="NextUnit")[^>]*\bVersion="([^"]+)"'

for path, pattern in pins.items():
    values = re.findall(pattern, Path(path).read_text(encoding="utf-8"))
    if old in values:
        sys.exit(f"{path}: still pinned to {old}")
    if not values or any(value != new for value in values):
        sys.exit(f"{path}: expected {new} pins, found {values}")
PY
```

## Summary

This document provides a complete checklist for releasing NextUnit NuGet packages. Following this process ensures:

- All version references are updated consistently
- Documentation remains accurate
- Users can smoothly upgrade to new versions
- Future releases can be automated with confidence

For questions or improvements to this process, please open an issue or discussion on GitHub.
