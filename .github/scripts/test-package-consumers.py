"""Exercise NuGet build assets outside the repository's MSBuild and test runner defaults."""

import argparse
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET


ROOT = Path(__file__).resolve().parents[2]
CONFIG = ROOT / ".github/NextUnit.PackageSmoke.NuGet.Config"
VERSION = ET.parse(ROOT / "Directory.Build.props").findtext(".//Version")
TEST_SDK = ET.parse(ROOT / "Directory.Packages.props").find(
    ".//PackageVersion[@Include='Microsoft.NET.Test.Sdk']"
).attrib["Version"]
TEST = "using NextUnit; public class Calc { [Test] public void Add() => Assert.Equal(4, 2 + 2); }"
FAILING_TEST = "using NextUnit; public class Calc { [Test] public void Add() => Assert.Equal(5, 2 + 2); }"


def dotnet(project, *args, failure=None, env=None):
    result = subprocess.run(
        ["dotnet", *args], cwd=project, env=env, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT
    )
    if failure is None:
        if result.returncode:
            raise RuntimeError(result.stdout)
    elif result.returncode == 0 or failure not in result.stdout:
        raise RuntimeError(f"Expected failure containing {failure!r}\n{result.stdout}")
    return result.stdout


def project(root, name, *packages, source=TEST, props="", items=""):
    directory = root / name
    directory.mkdir()
    for package in packages:
        version = TEST_SDK if package == "Microsoft.NET.Test.Sdk" else VERSION
        items += f'<PackageReference Include="{package}" Version="{version}" />'
    (directory / f"{name}.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <WarningsAsErrors>CS9057</WarningsAsErrors>
    {props}
  </PropertyGroup>
  <ItemGroup>{items}</ItemGroup>
</Project>
""")
    (directory / "Calc.cs").write_text(source)
    return directory


def build(directory, failure=None):
    print(f"Checking {directory.name}", flush=True)
    dotnet(directory, "restore", "--configfile", CONFIG)
    if directory.name == "Legacy":
        subprocess.run([
            "pwsh", "-NoProfile", "-File", ROOT / ".github/scripts/check-dependency-vulnerabilities.ps1",
            "-Root", directory, "-Target", "Legacy.csproj", "-RestoredOnly",
            "-Allowlist", ROOT / ".github/vulnerability-allowlist.txt", "-ExpiredEntryAction", "fail",
        ], cwd=directory, check=True)
    dotnet(directory, "build", "--no-restore", failure=failure)


def check_index(root, name, *packages):
    source = """using NextUnit;
using System.IO;
using System.Runtime.CompilerServices;
public class Calc
{
    [ModuleInitializer] public static void Start() => File.AppendAllText("initialized.txt", "1");
    [Test, Repeat(2), Arguments("private value")] public void Add(string value) { }
    [Test, KeyedData("cold"), KeyedData("hot")]
    public void Load(string key)
    {
        File.AppendAllText("loaded.txt", key);
        Assert.Equal("hot", key);
    }
}
"""
    directory = project(root, name, *packages, source=source, props="""
        <NextUnitGenerateTestIndex>true</NextUnitGenerateTestIndex>
        <NextUnitCompactRepeats>true</NextUnitCompactRepeats>
        <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
    """)
    build(directory)
    assets = json.loads((directory / "obj/project.assets.json").read_text())
    registry, = (directory / "obj").rglob("GeneratedTestRegistry.g.cs")
    if "CreateTestCases()" not in registry.read_text(encoding="utf-8-sig"):
        raise RuntimeError("The package did not pass the compact repeat option to the generator.")
    package = packages[-1]
    folder = Path(assets["project"]["restore"]["packagesPath"]) / assets["libraries"][f"{package}/{VERSION}"]["path"]
    props = json.loads(dotnet(directory, "msbuild", "-getProperty:NextUnitTestIndexTool,TargetPath"))["Properties"]
    tool = Path(props["NextUnitTestIndexTool"])
    if tool.resolve() != (folder / "tools/net10.0/NextUnit.TestIndex.dll").resolve():
        raise RuntimeError("NextUnitTestIndexTool must point to the DLL from the restored package.")
    assembly = Path(props["TargetPath"])
    if list(assembly.parent.glob("NextUnit.TestIndex.*")):
        raise RuntimeError("Index tooling leaked into the application output.")
    index = directory / "tests.json"
    dotnet(directory, tool, "export", assembly, index)
    listing = json.loads(dotnet(directory, tool, "list", assembly, index))
    hit = json.loads(dotnet(directory, tool, "find", assembly, index, "Calc.Add[0]#1"))
    miss = json.loads(dotnet(directory, tool, "find", assembly, index, "Calc.Add[0]#2"))
    keyed = json.loads(dotnet(directory, tool, "find", assembly, index, "Calc.Load[key-hot]"))
    if (listing["known"] != 4 or listing["dynamic"] != 0 or len(listing["entries"]) != 3
            or keyed["resolution"] != "known"
            or hit["resolution"] != "known" or miss["resolution"] != "absent"
            or "private value" in index.read_text()):
        raise RuntimeError(f"Incorrect static index in {package}")
    dotnet(directory, tool, "export", assembly, index, failure="create a new index file")
    if json.loads(dotnet(directory, tool, "list", assembly, index)) != listing:
        raise RuntimeError("A failed re-export changed the existing index.")
    dotnet(directory, tool, "list", tool, index, failure="digest mismatch")
    marker = directory / "initialized.txt"
    if marker.exists():
        raise RuntimeError("The index tool ran a test assembly initializer.")
    if package == "NextUnit":
        tests = json.loads(dotnet(directory, assembly, "--list-tests", "json", "--progress", "off", "--no-ansi"))["tests"]
        expected = ["Calc.Add[0]#0", "Calc.Add[0]#1", "Calc.Load[key-cold]", "Calc.Load[key-hot]"]
        if not marker.is_file() or [t["uid"] for t in tests] != expected:
            raise RuntimeError("Runtime discovery did not confirm the sentinel and indexed UIDs.")
        loads = directory / "loaded.txt"
        if loads.exists():
            raise RuntimeError("Discovery ran a keyed test body.")
        dotnet(directory, assembly, "--filter-uid", "Calc.Load[key-hot]", "--minimum-expected-tests", "1")
        if loads.read_text() != "hot":
            raise RuntimeError("Key selection must load just the selected input once.")


def check_discovery(root):
    source = """using NextUnit;
namespace Smoke;
public sealed class Calc
{
    [Test]
    public System.Threading.Tasks.Task Zed() => System.Threading.Tasks.Task.CompletedTask;
    [Test, Arguments(2), Arguments(3), DisplayName("Same label")]
    public void Add(int value) => Assert.Equal(2, value);
    [Test]
    public void Add() { }
}
"""
    directory = project(root, "Selection", "NextUnit", source=source)
    build(directory)
    run = ["run", "--no-build", "--", "--progress", "off", "--no-ansi"]
    listing = [*run, "--list-tests", "json"]
    tests = json.loads(dotnet(directory, *listing))["tests"]
    if tests != json.loads(dotnet(directory, *listing))["tests"]:
        raise RuntimeError("Repeated discovery returned different test metadata.")
    by_uid = {test["uid"]: test for test in tests}
    expected = {
        "Smoke.Calc.Zed": ("Zed", [], "System.Threading.Tasks.Task", "Task Zed()"),
        "Smoke.Calc.Add[0]": ("Add", ["System.Int32"], "System.Void", "void Add(int value)"),
        "Smoke.Calc.Add[1]": ("Add", ["System.Int32"], "System.Void", "void Add(int value)"),
        "Smoke.Calc.Add": ("Add", [], "System.Void", "void Add()"),
    }
    if len(tests) != len(expected) or set(by_uid) != set(expected):
        raise RuntimeError(f"Unexpected test identities: {tests}")
    for uid, test in by_uid.items():
        method, parameters, result, declaration = expected[uid]
        signature = test["type"]
        location = test["location"]
        if (signature["namespace"], signature["typeName"], signature["methodName"],
                signature["parameterTypeFullNames"], signature["returnTypeFullName"]) != (
                    "Smoke", "Calc", method, parameters, result
                ):
            raise RuntimeError(f"Incorrect method identity: {test}")
        if location["file"] != "Calc.cs" or declaration not in source.splitlines()[location["lineStart"]]:
            raise RuntimeError(f"Incorrect project-relative source: {test}")
    # The other row deliberately fails, so a filter ignored by the runner cannot pass this check.
    dotnet(directory, *run, "--filter-uid", by_uid["Smoke.Calc.Add[0]"]["uid"], "--minimum-expected-tests", "1")
    missing = subprocess.run(
        ["dotnet", *run, "--filter-uid", "Smoke.Calc.Missing"], cwd=directory, capture_output=True, text=True
    )
    if missing.returncode != 8:
        raise RuntimeError(f"An unknown test UID must report no tests (8): {missing.returncode} {missing.stdout}")

    results = directory / "TestResults"
    failed = subprocess.run(
        ["dotnet", *run, "--report-trx", "--report-trx-filename", "selection.trx", "--results-directory", results],
        cwd=directory, capture_output=True, text=True,
    )
    if failed.returncode != 2:
        raise RuntimeError(f"Expected one failing row: {failed.returncode} {failed.stdout}")
    output = failed.stdout + failed.stderr
    if not all(detail in output for detail in ("Expected: 2", "Actual: 3", "Calc.cs:")):
        raise RuntimeError(f"Expected the failing assertion values and source location: {output}")
    hints = [line.strip().removeprefix("Test UID: ") for line in output.splitlines()
             if line.strip().startswith("Test UID: ")]
    if hints != ["Smoke.Calc.Add[1]"] or any(
        by_uid[f"Smoke.Calc.Add[{index}]"]["displayName"] != "Same label" for index in range(2)
    ):
        raise RuntimeError(f"Expected a unique selection hint despite duplicate display names: {output}")
    rerun = subprocess.run(
        ["dotnet", *run, "--filter-uid", hints[0], "--minimum-expected-tests", "1",
         "--report-trx", "--report-trx-filename", "rerun.trx", "--results-directory", results],
        cwd=directory, capture_output=True, text=True,
    )
    if rerun.returncode != 2:
        raise RuntimeError(f"Could not rerun the failing row: {rerun.returncode} {rerun.stdout}")
    rows = ET.parse(results / "rerun.trx").findall(".//{*}UnitTestResult")
    if len(rows) != 1 or rows[0].get("outcome") != "Failed" or rows[0].get("testName") != "Same label":
        raise RuntimeError("The failure hint must rerun only the failing row and preserve its display name.")
    message = rows[0].findtext(".//{*}ErrorInfo/{*}Message", "")
    if "Expected: 2" not in message or "Test UID:" in message:
        raise RuntimeError(f"The TRX exception message must remain unchanged: {message}")
    report = ET.parse(results / "selection.trx")
    definitions = report.findall(".//{*}UnitTest")
    if len(definitions) != len(expected) or any(
        row.find("{*}TestMethod").attrib["name"] != row.attrib["name"] for row in definitions
    ):
        raise RuntimeError("TRX must preserve the display name on passing and failing rows.")


def selection_list(directory, args, name, *filters, env=None, shared=False):
    path = directory / (name + ".json")
    output = dotnet(directory, *args, "--list-tests", "json", "--nextunit-list-json", path, *filters, env=env)
    cases = json.loads(output)["tests"]
    metadata = json.loads(path.read_text(encoding="utf-8"))
    entries = {entry["uid"]: entry for entry in metadata["tests"]}
    if (set(metadata) != {"schema", "sharedDiagnostics", "tests"}
            or type(metadata["schema"]) is not int or metadata["schema"] != 1
            or metadata["sharedDiagnostics"] is not shared or len(entries) != len(metadata["tests"])
            or sorted(entries) != sorted(case["uid"] for case in cases)
            or any("selection" in case or "replayable" in case for case in cases)):
        raise RuntimeError("Selection metadata must match standard MTP discovery by UID.")
    fields = {"uid", "selection", "replayable", "positionDependent", "skipped", "runtimeRequired"}
    if any(set(entry) != fields for entry in entries.values()):
        raise RuntimeError("Selection metadata may only contain public identity and selection fields.")
    return cases, entries


def check_replay(root):
    source = """
using System;
using System.Collections.Generic;
using System.IO;
using NextUnit;

public class Cart
{
    public static IEnumerable<TestDataRow<int>> Rows()
    {
        var rotate = File.Exists(Path.Combine(AppContext.BaseDirectory, "rotate"));
        foreach (int id in rotate ? new[] { 2, 3, 1 } : new[] { 1, 2, 3 })
            yield return new TestDataRow<int>(id, displayName: "same")
            {
                Key = File.Exists(Path.Combine(AppContext.BaseDirectory, "unkeyed")) ? null : "parcel-" + id
            };
    }

    [Test, TestData(nameof(Rows)), Repeat(2), NotInParallel]
    public void Verify(int id)
    {
        File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "observed"), id.ToString());
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "fixed")))
            Assert.NotEqual(2, id);
    }

    [Test, Arguments(1)]
    public void Indexed(int id)
    {
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "unexpected"), id.ToString());
        throw new Exception("Positional row ran");
    }

    [Test, KeyedData("one")]
    public void Known(string key) => Assert.Equal("one", key);
}
"""
    directory = project(root, "Replay", "NextUnit", source=source)
    build(directory)
    binary = directory / "bin/Debug/net10.0"
    args = [binary / "Replay.dll", "--progress", "off", "--no-ansi"]
    cases, choices = selection_list(directory, args, "initial")
    target = "Cart.Verify:Cart.Rows[key-parcel-2]#1"
    if len(cases) != 8 or sum(row["uid"] == target for row in cases) != 1:
        raise RuntimeError(f"Unexpected replay listing: {cases!r}")
    if choices[target]["selection"] != "keyed" or not choices[target]["replayable"]:
        raise RuntimeError("The keyed dynamic row must support replay before the first run.")
    target = choices[target]["uid"]
    for expected in ["2", "22"]:
        output = dotnet(directory, *args, "--nextunit-replay", target, failure="Test UID: " + target)
        if ((binary / "observed").read_text() != expected or "failed: 1" not in output
                or "Position only:" in output):
            raise RuntimeError(f"Replay selected a different row: {output}")
        (binary / "rotate").touch()
    dotnet(directory, *args, "--nextunit-replay", "Cart.Known[key-one]", "--minimum-expected-tests", "1")
    dotnet(directory, *args, "--nextunit-replay", "Cart.Indexed[0]", failure="stable test or row")
    dotnet(directory, *args, "--nextunit-replay", "Cart.Missing", failure="Replay UID is missing")
    dotnet(directory, *args, "--nextunit-replay", target, "--test-name", "Other", failure="filtered out")
    dotnet(directory, *args, "--nextunit-replay", target, "--filter-uid", target, failure="Choose either")

    dotnet(directory, *args, "--nextunit-allow-positional", failure="requires --filter-uid")
    dotnet(directory, *args, "--filter-uid", "Cart.Indexed[0]", "--nextunit-html", directory / "guard.html",
           failure="--nextunit-allow-positional")
    blocked = (directory / "guard.html").read_text(encoding="utf-8")
    if ((binary / "unexpected").exists() or "Test discovery failed" not in blocked
            or "0 results recorded" not in blocked):
        raise RuntimeError("An unsafe HTML report run must stop before executing tests.")
    observed = binary / "observed"
    keyed = directory / "keyed.json"
    dotnet(directory, *args, "--filter-uid", target, "--nextunit-json", keyed, failure="Test UID: " + target)

    def sample(report, expected_error=None, *options):
        run = subprocess.run(
            [sys.executable, ROOT / "samples/replay-failure.py", args[0], report, *options],
            cwd=directory, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
        )
        if ((expected_error and (not run.returncode or expected_error not in run.stdout))
                or (not expected_error and run.returncode)):
            raise RuntimeError(f"Unexpected replay sample result: {run.stdout}")

    (binary / "rotate").unlink()
    sample(keyed, "Replay failed")
    malformed = directory / "bad.json"
    for changes in ({"total": True}, {"errors": -1, "failed": 2}):
        data = json.loads(keyed.read_text(encoding="utf-8"))
        data["summary"].update(changes)
        malformed.write_text(json.dumps(data))
        sample(malformed, "inconsistent counts")
    (binary / "fixed").touch()
    sample(keyed)
    (binary / "fixed").unlink()
    if observed.read_text() != "22222":
        raise RuntimeError("The agent sample did not select only the same input before and after repair.")

    # The same stored position now identifies a passing input despite the original failure.
    (binary / "unkeyed").touch()
    _, original = selection_list(directory, args, "positions")
    stored = original["Cart.Verify:Cart.Rows[1]#1"]
    if stored["replayable"] or not stored["positionDependent"] or stored["selection"] != "position":
        raise RuntimeError("Discovery must flag a positional UID before any failure report exists for it.")
    (binary / "rotate").touch()
    dotnet(directory, *args, "--nextunit-replay", stored["uid"], failure="Position only:")
    if observed.read_text() != "22222":
        raise RuntimeError("A stale positional UID must never replay a different row.")
    (binary / "rotate").unlink()
    indexed = directory / "indexed.json"
    page = directory / "indexed.html"
    output = dotnet(directory, *args, "--test-name", "same*", "--nextunit-json", indexed, "--nextunit-html", page,
                    failure="Position only:")
    for text in (output, page.read_text(encoding="utf-8")):
        if "Rediscover" not in text or "--nextunit-allow-positional" not in text:
            raise RuntimeError("Missing positional selection instructions.")
    positions = json.loads(indexed.read_text(encoding="utf-8"))
    if (positions["summary"]["failed"] != 2 or positions["summary"]["errors"]
            or sorted(observed.read_text()[5:]) != list("112233")):
        raise RuntimeError("Expected both repetitions of the second input to fail before reordering.")
    row = positions["failures"][0]
    if row["selection"] != "position" or row["replayable"] or not row["positionDependent"]:
        raise RuntimeError("Expected a positional dynamic row.")
    (binary / "rotate").touch()
    observed.write_text("")
    sample(indexed, "Expected one failure")
    sample(indexed, "Unsafe selection", "--index", "0")
    saved = ["--filter-uid", row["uid"], "--minimum-expected-tests", "1"]

    def check_shared_guard(env, *report):
        before = observed.read_text()
        message = dotnet(directory, *args, *saved, *report, env=env, failure="NEXTUNIT-POSITIONAL-UID")
        if (row["uid"] in message or "Cart.Verify" in message or "--nextunit-allow-positional" not in message
                or "reordering" not in message or observed.read_text() != before):
            raise RuntimeError("Shared diagnostics must block reordered positions with a fixed, UID-free message.")

    shared = {**os.environ, "NEXTUNIT_SHARED_DIAGNOSTICS": "1"}
    check_shared_guard(shared)
    check_shared_guard(shared, "--nextunit-json", directory / "shared.json")
    check_shared_guard(shared, "--nextunit-html", directory / "shared.html")
    shared_json = (directory / "shared.json").read_text(encoding="utf-8")
    shared_html = (directory / "shared.html").read_text(encoding="utf-8")
    if any("Cart.Verify" in text or row["uid"] in text for text in (shared_json, shared_html)):
        raise RuntimeError("The blocked selector leaked into a shared report.")
    result = json.loads(shared_json)
    if result["completed"] or result["summary"]["total"] or "0 results recorded" not in shared_html:
        raise RuntimeError("Shared positional selection must stop before any test runs.")
    rejected = directory / "rejected.json"
    blocked = dotnet(directory, *args, "--filter-uid", "Cart.Known[key-one]", row["uid"],
                     "--nextunit-json", rejected, failure="--nextunit-allow-positional")
    if row["uid"] not in blocked or "Cart.Known[key-one]" in blocked:
        raise RuntimeError("The guard must identify only the positional selection.")
    result = json.loads(rejected.read_text(encoding="utf-8"))
    if result["completed"] or result["summary"]["total"] or observed.read_text():
        raise RuntimeError("A saved position must not silently select a different input.")
    output = dotnet(directory, *args, *saved)
    if "A different input can pass" not in output or observed.read_text() != "3":
        raise RuntimeError("Legacy positional selection must warn even on success.")
    dotnet(directory, *args, *saved, "--nextunit-json", directory / "explicit.json", "--nextunit-allow-positional")
    explicit = json.loads((directory / "explicit.json").read_text(encoding="utf-8"))
    if (observed.read_text() != "33" or not explicit["completed"]
            or explicit["summary"]["total"] != 1 or explicit["summary"]["passed"] != 1):
        raise RuntimeError("Explicit positional selection did not run the current row.")

    runtime = binary / "Replay.runtimeconfig.json"
    config = json.loads(runtime.read_text(encoding="utf-8-sig"))
    config["runtimeOptions"].setdefault("configProperties", {})["NextUnit.GuardPositionalUids"] = True
    runtime.write_text(json.dumps(config))
    dotnet(directory, *args, *saved, failure="--nextunit-allow-positional")
    listing = json.loads(dotnet(directory, *args, "--list-tests", "json", "--filter-uid", row["uid"]))
    if [test["uid"] for test in listing["tests"]] != [row["uid"]]:
        raise RuntimeError("The positional guard must not prevent discovery.")
    if observed.read_text() != "33":
        raise RuntimeError("The project guard must work without a report.")
    dotnet(directory, *args, *saved, "--nextunit-allow-positional", env=shared)
    if observed.read_text() != "333":
        raise RuntimeError("Shared mode must honor an explicit choice to run the current position.")
    del config["runtimeOptions"]["configProperties"]["NextUnit.GuardPositionalUids"]
    config["runtimeOptions"]["configProperties"]["NextUnit.SharedDiagnostics"] = True
    runtime.write_text(json.dumps(config))
    runtime_only = os.environ.copy()
    runtime_only.pop("NEXTUNIT_SHARED_DIAGNOSTICS", None)
    check_shared_guard(runtime_only)
    _, listed = selection_list(directory, args, "filtered", "--filter-uid", row["uid"], env=runtime_only, shared=True)
    if listed != {row["uid"]: original[row["uid"]]}:
        raise RuntimeError("Shared mode must still allow rediscovery of the blocked position.")
    dotnet(directory, *args, "--nextunit-replay", "Cart.Known[key-one]", "--minimum-expected-tests", "1", env=runtime_only)
    if observed.read_text() != "333":
        raise RuntimeError("Rediscovery and keyed replay must not run the positional row.")


def check_isolated_replay(root):
    source = """using NextUnit;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

public class Sale
{
    private static void Mark(string value) =>
        File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "events"), value);
    [Before(LifecycleScope.Session)] public static void Start() => Mark("S");
    [After(LifecycleScope.Session)] public static void End() => Mark("E");
    [Before(LifecycleScope.Test)] public void SetUp() => Mark("B");
    [After(LifecycleScope.Test)] public void TearDown() => Mark("A");

    [Test] public void Fast() => Mark("P");
    [Test, KeyedData("one")] public void Inline(string key) => Mark("K");
    [Test, DependsOn(nameof(Fast))] public void Dependent() => Mark("D");
    [Test, DependsOn(nameof(Fast)), KeyedData("two")] public void Keyed(string key) => Mark("K");
    [Test, Arguments(1)] public void Positional(int value) => Mark("Q");
    [Test, Skip("not available")] public void Disabled() => Mark("X");
    [Test, DependsOn(nameof(Fast))] public void Offline() => Assert.Skip("offline");
    [Test, DependsOn(nameof(Fast))] public void Broken() => Assert.Equal(1, 2);
    [Test, DependsOn(nameof(Fast)), TestData(nameof(Items))] public void Selected(int value) => Mark(value.ToString());

    public static async IAsyncEnumerable<TestDataRow<int>> Items()
    {
        Mark("I");
        await Task.Yield();
        try
        {
            yield return new TestDataRow<int>(1) { Key = "small" };
            yield return new TestDataRow<int>(2) { Key = "large" };
            Mark("T");
        }
        finally { Mark("F"); }
    }
    [Test, TestData(nameof(Items)), TestData(nameof(Eager)), Repeat(2)]
    public void Line(int value) => Mark(value.ToString());

    public static IEnumerable<object[]> Eager()
    {
        Mark("U");
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, "poison")))
            throw new InvalidOperationException("Unrelated provider invoked");
        yield return new object[] { 1 };
    }
    [Test, TestData(nameof(Eager))] public void Lines(int value) { }

    public static IEnumerable<int> Many()
    {
        Mark("L");
        return System.Linq.Enumerable.Range(0, 10_000);
    }
    [Test, TestData(nameof(Many))] public void Bulk(int value) { }

    public static IEnumerable<object[]> Deferred() { Mark("Z"); yield return new object[] { 7 }; }
    [Test, TestData(nameof(Deferred), DeferredEnumeration = true), Repeat(2)]
    public void Group(int value) { }

    public class Source : IEnumerable<TestDataRow<int>>, IDisposable
    {
        public Source() => Mark("C");
        public IEnumerator<TestDataRow<int>> GetEnumerator()
        {
            yield return new TestDataRow<int>(3) { Key = "other" };
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public void Dispose() => Mark("X");
    }
    [Test, ClassDataSource<Source>] public void Extra(int value) => Mark(value.ToString());

    public static IEnumerable<int> Values() { Mark("V"); yield return 1; }
    [Test] public void Combo([ValuesFromMember(nameof(Values))] int number) { }
}
"""
    directory = project(root, "IsolatedReplay", "NextUnit", source=source)
    build(directory)
    binary = directory / "bin/Debug/net10.0"
    args = [binary / "IsolatedReplay.dll", "--progress", "off", "--no-ansi"]
    events = binary / "events"
    listed = json.loads(dotnet(directory, *args, "--list-tests", "json"))["tests"]
    extra = next(case["uid"] for case in listed if "Extra:" in case["uid"])
    providers = events.read_text().split("S")[0]
    if providers.count("L") != 1 or sum(case["uid"].startswith("Sale.Bulk:") for case in listed) != 10_000:
        raise RuntimeError("Discovery must enumerate the unrelated 10,000-row source once.")
    if not set("IUTFVC").issubset(providers) or "Z" in providers or providers.count("U") != 2:
        raise RuntimeError(f"Missing providers in full discovery: {events.read_text()}")
    events.write_text("")
    dotnet(directory, *args, "--filter-uid", "Sale.Fast", "Sale.Missing", "--minimum-expected-tests", "1")
    if events.read_text() != providers + "SBPAEX":
        raise RuntimeError(f"Multi-UID filtering changed provider order: {events.read_text()!r}")
    events.write_text("")
    group = next(case["uid"] for case in listed if "Sale.Group:" in case["uid"])
    dotnet(directory, *args, "--nextunit-replay", group, failure="stable test or row")
    for stale in ["Sale.Extra:ClassData:Renamed[key-other]", "Sale.Combo:Sale.Old[key-X]", "Sale.Line:Sale.Old[key-X]"]:
        dotnet(directory, *args, "--nextunit-replay", stale, failure="Replay UID is missing")
    if events.read_text():
        raise RuntimeError(f"Stale selection or deferred replay invoked providers: {events.read_text()!r}")
    (binary / "poison").touch()
    for uid, expected in [("Sale.Fast", "SBPAE"), ("Sale.Line:Sale.Items[key-large]#1", "ITFSB2AE"),
                          (extra, "CSB3AEX")]:
        events.write_text("")
        dotnet(directory, *args, "--nextunit-replay", uid, "--minimum-expected-tests", "1")
        if events.read_text() != expected:
            raise RuntimeError(f"Unexpected provider or lifecycle order for {uid}: {events.read_text()!r}")
    events.write_text("")
    dotnet(directory, *args, "--nextunit-replay", "Sale.Dependent", failure="Test UID: Sale.Dependent")
    if events.read_text() != "SE":
        raise RuntimeError(f"Prerequisite handling changed: {events.read_text()!r}")
    for uid, expected in [("Sale.Fast", "SBPAE"), ("Sale.Inline[key-one]", "SBKAE")]:
        events.write_text("")
        dotnet(directory, *args, "--filter-uid", uid, "--minimum-expected-tests", "1")
        if events.read_text() != expected:
            raise RuntimeError(f"Unexpected provider or lifecycle for single UID {uid}: {events.read_text()!r}")
    for selection in [
        ["Sale.Fast", "Sale.Fast"], ["Sale.Unknown"], ["Sale.Disabled"], ["Sale.Dependent"],
        ["Sale.Positional[0]"], [group], [extra], ["Sale.Fast", "--list-tests", "json"],
        ["Sale.Fast", "--nextunit-allow-positional"], ["Sale.Fast", "--test-name", "*Lines*"],
    ]:
        dotnet(directory, *args, "--filter-uid", *selection, failure="Unrelated provider invoked")
    eager = next(case["uid"] for case in listed if "Sale.Lines:" in case["uid"])
    check_replay_batch(directory, args, events, group, eager)

    # The SDK starts MTP in server mode even for a single command-line run.
    events.write_text("")
    env = os.environ.copy()
    env.pop("DOTNET_TEST_RUNNER", None)
    (directory / "global.json").write_text(json.dumps({
        "sdk": {"version": dotnet(directory, "--version").strip(), "rollForward": "disable"},
        "test": {"runner": "Microsoft.Testing.Platform"},
    }))
    dotnet(directory, "test", "--project", "IsolatedReplay.csproj", "--no-build",
           "--filter-uid", "Sale.Fast", "--minimum-expected-tests", "1", env=env)
    if events.read_text() != "SBPAE":
        raise RuntimeError(f"Unexpected provider or lifecycle for dotnet test: {events.read_text()!r}")
    dotnet(directory, "test", "--project", "IsolatedReplay.csproj", "--no-build",
           "--filter-uid", "Sale.Fast", "--list-tests", failure="Unrelated provider invoked", env=env)


def check_replay_batch(directory, args, events, group, eager):
    batch = ["--nextunit-replay-batch", "Sale.Fast"]
    events.write_text("")
    for tail, message in [
        (["Sale.Stale"], "missing or filtered out"),
        (["Sale.Fast"], "duplicate"),
        (["Sale.Disabled"], "statically skipped"),
        (["Sale.Positional[0]"], "stable test or row"),
        ([group], "stable test or row"),
        (["Sale.Dependent", "--test-name", "*Fast*"], "missing or filtered out"),
        (["--filter-uid", "Sale.Fast"], "cannot be combined"),
        (["--nextunit-replay", "Sale.Fast"], "cannot be combined"),
        (["--list-tests", "json"], "cannot be combined"),
        (["--nextunit-allow-positional"], "cannot be combined"),
    ]:
        dotnet(directory, *args, *batch, *tail, failure=message)
    problems = dotnet(directory, *args, *batch, "Sale.Missing", "Sale.Disabled", "Sale.Unknown", "Sale.Old",
                      failure="Argument 2:")
    if not all(fragment in problems for fragment in ("Argument 3:", "Argument 4:", "(+1 more)")):
        raise RuntimeError("Expected a bounded list of invalid batch argument numbers.")
    missing = dotnet(directory, *args, "--nextunit-replay-batch", "Sale.Offline", "Sale.Dependent", "Sale.Broken",
                     "Sale.Keyed[key-two]", failure="missing prerequisite")
    if not all(fragment in missing for fragment in ("Argument 1:", "Argument 2:", "Argument 3:", "(+1 more)")):
        raise RuntimeError("Missing prerequisites should refer to the original batch arguments.")
    rejected = directory / "missing.json"
    shared = {**os.environ, "NEXTUNIT_SHARED_DIAGNOSTICS": "1"}
    output = dotnet(directory, *args, *batch, "Sale.Private", "--nextunit-json", rejected,
                    failure="NEXTUNIT-BATCH", env=shared)
    raw = rejected.read_text(encoding="utf-8")
    if "Sale." in output + raw or json.loads(raw)["completed"] or events.read_text():
        raise RuntimeError("A rejected batch must omit identifiers and stop before session setup or execution.")
    output = dotnet(directory, *args, *batch, eager, failure="Details omitted by NextUnit.SharedDiagnostics", env=shared)
    if ("Sale." in output or "Unrelated provider" in output or "NEXTUNIT-BATCH" in output
            or events.read_text() != "U"):
        raise RuntimeError("Shared provider failures must stay redacted and distinct from selection errors.")

    passed = directory / "batch.json"
    events.write_text("")
    dotnet(directory, *args, *batch, "Sale.Keyed[key-two]", "--nextunit-json", passed)
    result = json.loads(passed.read_text(encoding="utf-8"))
    if not result["completed"] or result["summary"]["passed"] != 2 or events.read_text() != "SBPABKAE":
        raise RuntimeError(f"Expected exactly the two requested tests in dependency order: {events.read_text()!r}")

    events.write_text("")
    dotnet(directory, *args, *batch, "Sale.Selected:Sale.Items[key-large]", "--minimum-expected-tests", "2")
    if events.read_text() != "ITFSBPAB2AE":
        raise RuntimeError(f"Expected only the matching data source and keyed row: {events.read_text()!r}")

    failed = directory / "failed-batch.json"
    dotnet(directory, *args, *batch, "Sale.Broken", "--nextunit-json", failed, failure="Test UID: Sale.Broken")
    result = json.loads(failed.read_text(encoding="utf-8"))
    if not result["completed"] or result["summary"]["failed"] != 1 or result["summary"]["passed"] != 1:
        raise RuntimeError("An assertion failure must retain its outcome in a completed batch.")

    skipped = directory / "skip.json"
    events.write_text("")
    dotnet(directory, *args, *batch, "Sale.Offline", "--nextunit-json", skipped, failure="NEXTUNIT-BATCH-INCOMPLETE")
    result = json.loads(skipped.read_text(encoding="utf-8"))
    if (result["completed"] or not result["sessionFailed"] or result["summary"]["skipped"] != 1
            or result["summary"]["passed"] != 1 or not events.read_text().endswith("E")):
        raise RuntimeError("A runtime skip must leave the batch incomplete without bypassing teardown.")


def check_descriptor_defaults(root):
    directory = project(root, "DescriptorDefaults", "NextUnit", source="""using System.Linq;
using NextUnit;
using NextUnit.Generated;
using NextUnit.Internal;
public class Options
{
    [Test]
    public void Plain()
    {
        var cases = GeneratedTestRegistry.TestCases;
        var plain = cases.Single(t => t.MethodName == nameof(Plain));
        static void CheckDefaults(LifecycleInfo hooks, ParallelInfo parallel, RetryInfo retry)
        {
            Assert.Null(hooks.ClassInstanceFactory);
            Assert.Empty(hooks.BeforeTestMethods);
            Assert.Empty(hooks.AfterTestMethods);
            Assert.Empty(hooks.BeforeClassMethods);
            Assert.Empty(hooks.AfterClassMethods);
            Assert.Empty(hooks.BeforeAssemblyMethods);
            Assert.Empty(hooks.AfterAssemblyMethods);
            Assert.Empty(hooks.BeforeSessionMethods);
            Assert.Empty(hooks.AfterSessionMethods);
            Assert.False(parallel.NotInParallel);
            Assert.Empty(parallel.ConstraintKeys);
            Assert.Null(parallel.ParallelLimit);
            Assert.Null(parallel.ParallelGroup);
            Assert.Null(retry.Count);
            Assert.Equal(0, retry.DelayMs);
            Assert.Null(retry.PolicyFactory);
            Assert.False(retry.IsFlaky);
            Assert.Null(retry.FlakyReason);
        }

        CheckDefaults(plain.Lifecycle, plain.Parallel, plain.Retry);
        var defaults = new TestCaseDescriptor();
        Assert.Same(defaults.Parallel, plain.Parallel);
        Assert.Same(defaults.Lifecycle, plain.Lifecycle);
        Assert.Same(defaults.Retry, plain.Retry);
        Assert.Null(plain.Arguments);
        Assert.Null(plain.RepeatIndex);
        Assert.Empty(plain.Categories);
        Assert.Empty(plain.Tags);
        Assert.False(plain.IsSkipped);
        Assert.False(plain.IsExplicit);
        Assert.False(plain.RequiresTestContext);
        Assert.False(plain.RequiresTestOutput);
        Assert.Empty(plain.Dependencies);
        Assert.Empty(plain.DependencyInfos);
        Assert.Null(plain.SkipReason);
        Assert.Null(plain.ExplicitReason);
        Assert.Null(plain.TimeoutMs);
        Assert.Null(plain.CustomDisplayNameTemplate);
        Assert.Null(plain.DisplayNameFormatterType);
        Assert.Equal(0, plain.Priority);

        var source = GeneratedTestRegistry.TestDataDescriptors.Single();
        CheckDefaults(source.Lifecycle, source.Parallel, source.Retry);
        Assert.Null(source.TimeoutMs);
        Assert.Empty(source.Categories);
        Assert.Empty(source.Dependencies);
        Assert.Empty(source.DependencyInfos);
        Assert.Empty(source.Tags);
        Assert.False(source.IsSkipped);
        Assert.False(source.IsExplicit);
        Assert.False(source.RequiresTestContext);
        Assert.False(source.RequiresTestOutput);
        Assert.Null(source.SkipReason);
        Assert.Null(source.ExplicitReason);
        Assert.Null(source.RepeatCount);
        Assert.Null(source.CustomDisplayNameTemplate);
        Assert.Null(source.DisplayNameFormatterType);
        Assert.Equal(0, source.Priority);

        var fromClass = GeneratedTestRegistry.ClassDataSourceDescriptors.Single();
        CheckDefaults(fromClass.Lifecycle, fromClass.Parallel, fromClass.Retry);
        Assert.Null(fromClass.TimeoutMs);
        Assert.Empty(fromClass.Categories);
        Assert.Empty(fromClass.Dependencies);
        Assert.Empty(fromClass.DependencyInfos);
        Assert.Empty(fromClass.Tags);
        Assert.False(fromClass.IsSkipped);
        Assert.False(fromClass.IsExplicit);
        Assert.False(fromClass.RequiresTestContext);
        Assert.False(fromClass.RequiresTestOutput);
        Assert.Null(fromClass.SkipReason);
        Assert.Null(fromClass.ExplicitReason);
        Assert.Null(fromClass.RepeatCount);
        Assert.Null(fromClass.CustomDisplayNameTemplate);
        Assert.Null(fromClass.DisplayNameFormatterType);
        Assert.Equal(0, fromClass.Priority);

        var combined = GeneratedTestRegistry.CombinedDataSourceDescriptors.Single();
        CheckDefaults(combined.Lifecycle, combined.Parallel, combined.Retry);
        Assert.Null(combined.TimeoutMs);
        Assert.Empty(combined.Categories);
        Assert.Empty(combined.Dependencies);
        Assert.Empty(combined.DependencyInfos);
        Assert.Empty(combined.Tags);
        Assert.False(combined.IsSkipped);
        Assert.False(combined.IsExplicit);
        Assert.False(combined.RequiresTestContext);
        Assert.False(combined.RequiresTestOutput);
        Assert.Null(combined.SkipReason);
        Assert.Null(combined.ExplicitReason);
        Assert.Null(combined.RepeatCount);
        Assert.Null(combined.CustomDisplayNameTemplate);
        Assert.Null(combined.DisplayNameFormatterType);
        Assert.Equal(0, combined.Priority);

        var decorated = cases.Where(t => t.MethodName == nameof(Custom)).OrderBy(t => t.RepeatIndex).ToArray();
        Assert.Equal(2, decorated.Length);
        for (int i = 0; i < decorated.Length; i++)
        {
            var row = decorated[i];
            Assert.Equal(i, row.RepeatIndex!.Value);
            Assert.Equal(17, (int)row.Arguments!.Single()!);
            Assert.True(row.Parallel.NotInParallel);
            Assert.Equal("group", row.Parallel.ConstraintKeys.Single());
            Assert.Equal("important", row.Categories.Single());
            Assert.Equal("tag", row.Tags.Single());
            Assert.Equal(5, row.Priority);
            Assert.Equal(30000, row.TimeoutMs!.Value);
            Assert.Equal(1, row.Retry.Count!.Value);
            Assert.Equal(50, row.Retry.DelayMs);
        }
    }

    public static object[][] Data() => new[] { new object[] { 23 } };
    [Test, TestData(nameof(Data))]
    public void Dynamic(int argument) => Assert.Equal(23, argument);

    public class Rows : System.Collections.Generic.List<object[]>
    {
        public Rows() => Add(new object[] { 7 });
    }

    [Test, ClassDataSource<Rows>]
    public void FromClass(int value) => Assert.Equal(7, value);

    public static int[] Numbers() => new[] { 11 };

    [Test]
    public void Combined([ValuesFromMember(nameof(Numbers))] int value, [Values(2)] int factor)
        => Assert.Equal(22, value * factor);

    [Test, Arguments(17), Repeat(2), ExecutionPriority(5), Category("important"), Tag("tag")]
    [Retry(1, 50), NotInParallel("group"), Timeout(30000)]
    public void Custom(int argument) => Assert.Equal(17, argument);
}
""")
    build(directory)
    dotnet(directory, directory / "bin/Debug/net10.0/DescriptorDefaults.dll", "--minimum-expected-tests", "6")


def check_reports(root):
    source = """using NextUnit;
using System;
using System.Collections.Generic;
public class Cart
{
    [Test] public void Success() { }
    [Test, Skip("later")] public void Pending() { }
    [Test] public void Plain() => Assert.Equal(1, 2);
    [Test, Arguments(1)] public void Index(int id) => Assert.Equal(2, id);
    [Test, KeyedData("a")] public void Known(string key)
    {
        NextUnit.Core.TestContext.Current!.Output.WriteLine("output-only-marker");
        throw new InvalidOperationException("<script>alert(1)</script> & " + key);
    }
    public static IEnumerable<object[]> Rows() => new[] { new object[] { 1 } };
    [Test, TestData(nameof(Rows), DeferredEnumeration = true)]
    public void Later(int id) => Assert.Equal(2, id);
}
"""
    directory = project(root, "Reports", "NextUnit", source=source)
    build(directory)
    args = [directory / "bin/Debug/net10.0/Reports.dll", "--progress", "off", "--no-ansi"]
    report = directory / "failures.json"
    html = directory / "run.html"
    destination = directory / "choices.json"
    dotnet(directory, *args, "--nextunit-list-json", destination, failure="requires --list-tests json")
    dotnet(directory, *args, "--list-tests", "json", "--nextunit-list-json", destination,
           "--nextunit-json", destination, failure="require different paths")
    cases, entries = selection_list(directory, args, "choices", "--nextunit-json", report, "--nextunit-html", html)
    dotnet(directory, *args, "--list-tests", "json", "--nextunit-list-json", destination, failure="requires a new file")
    if not entries["Cart.Pending"]["skipped"] or entries["Cart.Pending"]["replayable"]:
        raise RuntimeError("A skipped declaration cannot be replayed.")
    if report.exists() or html.exists():
        raise RuntimeError("Discovery created an execution report")
    dotnet(directory, *args, "--nextunit-json", report, "--nextunit-html", html, failure="Test UID: Cart.Plain")
    page = html.read_text(encoding="utf-8")
    if (not all(label in page for label in ("6 results", "Cart.Success", "Cart.Pending", "Cart.Known[key-a]",
                                           "Position only", "deferred group", "&lt;script&gt;", "default-src 'none'"))
            or "<script" in page.lower() or "output-only-marker" in page):
        raise RuntimeError("Incomplete or unsafe HTML report")
    dotnet(directory, *args, "--nextunit-html", html, failure="requires a new file")
    dotnet(directory, *args, "--nextunit-html", directory / "report.txt", failure="new .html file")
    passed = directory / "passed.html"
    dotnet(directory, *args, "--nextunit-replay", "Cart.Success", "--nextunit-html", passed)
    if "Tests passed" not in passed.read_text(encoding="utf-8") or html.read_text(encoding="utf-8") != page:
        raise RuntimeError("Missing passing result or overwritten report")
    raw = report.read_text(encoding="utf-8")
    data = json.loads(raw)
    if (data["schema"] != 1 or not data["completed"] or data["sessionFailed"] is not False
            or data["summary"] != dict(total=6, passed=1, skipped=1, failed=3, errors=1, omittedFailures=0)
            or len(data["failures"]) != 4 or "output-only-marker" in raw):
        raise RuntimeError(f"Unexpected run report: {data!r}")
    kinds = {row["selection"]: row for row in data["failures"]}
    for kind, uid in [("test", "Cart.Plain"), ("keyed", "Cart.Known[key-a]"), ("position", "Cart.Index[0]"),
                      ("deferredGroup", next(t["uid"] for t in cases if "Cart.Later" in t["uid"]))]:
        row = kinds[kind]
        choice = entries[uid]
        if (any(choice[k] != row[k] for k in ("selection", "replayable", "positionDependent"))
                or choice["runtimeRequired"] != (kind == "deferredGroup")):
            raise RuntimeError("Discovery and failure metadata must agree on replay safety.")
        if (row["uid"] != uid or (row["resultUid"] == uid) != (kind != "deferredGroup")
                or row["replayable"] != (kind in ("test", "keyed")) or row["positionDependent"] != (kind == "position")
                or row["location"]["file"] != "Calc.cs" or row["durationMs"] < 0
                or not row["message"] or not row["exceptionType"]):
            raise RuntimeError(f"Incorrect failure record: {row!r}")
    selected = kinds["keyed"]
    if ("void Known(" not in source.splitlines()[selected["location"]["lineStart"]]
            or selected["exceptionType"] != "System.InvalidOperationException"
            or selected["message"] != "<script>alert(1)</script> & a"):
        raise RuntimeError(f"Incorrect keyed failure: {selected!r}")
    dotnet(directory, *args, "--nextunit-replay", selected["uid"], failure="Test UID: " + selected["uid"])
    dotnet(directory, *args, "--nextunit-json", report, failure="requires a new file")
    if report.read_text(encoding="utf-8") != raw:
        raise RuntimeError("Existing report overwritten")
    clean = directory / "clean.json"
    dotnet(directory, *args, "--nextunit-replay", "Cart.Success", "--nextunit-json", clean)
    result = json.loads(clean.read_text(encoding="utf-8"))
    if result["failures"] or result["summary"]["passed"] != 1 or result["summary"]["total"] != 1:
        raise RuntimeError(f"Unexpected passing run report: {result!r}")


def check_source_limits(root):
    directory = project(root, "SourceLimits", "NextUnit", source="""using NextUnit;
using System;
using System.Collections.Generic;
using System.IO;
public sealed class Sources
{
    public static IEnumerable<object[]> Rows()
    {
        try
        {
            yield return new object[] { 1 };
            yield return new object[] { 2 };
            yield return new object[] { 3 };
        }
        finally { File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "closed.txt"), "x"); }
    }
    public static IEnumerable<object[]> Eager() =>
        Environment.GetEnvironmentVariable("DEFER_ROWS") == "1" ? new[] { new object[] { 1 } } : Rows();
    [Test, TestData(nameof(Eager)), Repeat(2)]
    public void Immediate(int value) { }
    [Test, TestData(nameof(Rows), DeferredEnumeration = true), Repeat(2)]
    public void Later(int value) { }
}
""")
    build(directory)
    variable = "NEXTUNIT_MAX_SOURCE_CASES"
    for scenario, limit, deferred, code, passes, failures in [
        ("exact", 6, False, 0, 12, 0),
        ("discovery", 5, False, 10, 0, 0),
        ("execution", 5, True, 2, 2, 1),
    ]:
        marker = directory / "bin/Debug/net10.0/closed.txt"
        marker.unlink(missing_ok=True)
        report = directory / f"{scenario}.trx"
        result = subprocess.run(
            ["dotnet", "run", "--no-build", "--", "--progress", "off", "--no-ansi",
             "--report-trx", "--report-trx-filename", report.name, "--results-directory", directory],
            cwd=directory, env={**os.environ, variable: str(limit), "DEFER_ROWS": str(int(deferred))},
            text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
        )
        if result.returncode != code or (code and variable not in result.stdout):
            raise RuntimeError(f"Unexpected source limit result for {scenario}: {result.returncode} {result.stdout}")
        if not marker.is_file() or marker.read_text() != ("xx" if scenario == "exact" else "x"):
            raise RuntimeError(f"Unexpected number of source disposals for {scenario}.")
        rows = ET.parse(report).findall(".//{*}UnitTestResult")
        outcomes = sorted(row.get("outcome") for row in rows)
        if outcomes != ["Failed"] * failures + ["Passed"] * passes:
            raise RuntimeError(f"Partial or missing results for {scenario}: {outcomes}")
        if failures and variable not in report.read_text(encoding="utf-8-sig"):
            raise RuntimeError("The deferred source failure must explain the limit in TRX.")


def check_structural_diagnostics(root):
    source = """using NextUnit;
using System;
using System.Collections.Generic;
using System.IO;

public sealed class Comparisons
{
    private const string Marker = "example-private-value";

    public sealed class Value
    {
        public string Text => ReadForDisplay();
        public override string ToString() => ReadForDisplay();
    }

    private static string ReadForDisplay()
    {
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "accessed.txt"), Marker);
        return Marker;
    }

    private sealed class CustomRow : ITestDataRow
    {
        public object Data => new Value();
        public string DisplayName => ReadForDisplay();
        public IReadOnlyList<string> Categories => new[] { "Sample" };
        public IReadOnlyList<string> Tags => Array.Empty<string>();
        public string SkipReason => null;
    }

    public static IEnumerable<object> Rows()
    {
        yield return new CustomRow();
        yield return new object[] { new Value() };
    }

    [Test, TestData(nameof(Rows)), Repeat(2)]
    public void Compare(Value value) => Assert.Equal(new Value(), value);

    [Test, Arguments(Marker), Repeat(2)]
    public void Literal(string value) => Assert.Equal("other", value);

    [Test, Repeat(2), DisplayName("Plain")]
    public void Controls()
    {
        string Failure(Action check) => Assert.ThrowsExactly<AssertionFailedException>(check).Message;
        void Check(Action check) => Assert.DoesNotContainSubstring(Marker, Failure(check));
        Check(() => Assert.NotEqual(Marker, Marker));
        Check(() => Assert.Equal(Marker, "other", StringComparer.Ordinal));
        Check(() => Assert.Contains(Marker, "other"));
        Check(() => Assert.StartsWith(Marker, "other"));
        Check(() => Assert.EndsWith(Marker, "other"));
        Check(() => Assert.Same(new Value(), new Value()));
        Check(() => Assert.Contains(new Value(), Array.Empty<Value>()));
        Assert.DoesNotContainSubstring("12345", Failure(() => Assert.Equal(12345d, 98765d, 0.1)));
        Assert.DoesNotContainSubstring("12345", Failure(() => Assert.InRange(12345, 0, 1)));
        Assert.DoesNotContainSubstring("12345", Failure(() => Assert.NotInRange(12345, 0, 20000)));
        Assert.Equal(Marker, Failure(() => Assert.Equal(1, 2, Marker)));
        var error = Failure(() => Assert.Equal(new[] { Marker }, new[] { "other" }));
        Assert.Contains("index 0", error);
        Assert.DoesNotContainSubstring(Marker, error);
    }
}
"""
    directory = project(root, "Structural", "NextUnit", source=source, items="""
        <RuntimeHostConfigurationOption Include="NextUnit.StructuralDiagnostics" Value="true" />
    """)
    build(directory)
    run = ["run", "--no-build", "--", "--no-banner", "--progress", "off", "--no-ansi"]
    listing = dotnet(directory, *run, "--list-tests", "json")
    tests = json.loads(listing)["tests"]
    values = [test for test in tests if test["type"]["methodName"] != "Controls"]
    ids = {test["uid"] for test in values}
    marker = "example-private-value"
    controls = {test["displayName"] for test in tests if test["type"]["methodName"] == "Controls"}
    if controls != {"Plain (Repeat #1)", "Plain (Repeat #2)"}:
        raise RuntimeError(f"Unexpected names for parameterless repeats {controls!r}.")
    if (len(tests) != 8 or len(ids) != 6 or marker in listing
            or any(test["displayName"] != test["uid"] for test in values)):
        raise RuntimeError("Expected six distinct input UIDs without display values.")

    def failures(name, *args):
        result = subprocess.run(
            ["dotnet", *run, *args, "--report-trx", "--report-trx-filename", name, "--results-directory", directory],
            cwd=directory, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
        )
        report = directory / name
        if result.returncode != 2 or not report.is_file():
            raise RuntimeError(f"Expected exit 2 and {name}, got exit {result.returncode}.\n{result.stdout}")
        xml = report.read_text(encoding="utf-8-sig")
        if marker in xml:
            raise RuntimeError(f"An input value appeared in {name}.")
        if marker in result.stdout:
            raise RuntimeError(f"An input value appeared in console output for {name}.")
        if (directory / "bin/Debug/net10.0/accessed.txt").exists():
            raise RuntimeError("A display-only property or formatter ran.")
        return ET.fromstring(xml).findall(".//{*}UnitTestResult")

    results = failures("all.trx")
    failed = {row.get("testName") for row in results if row.get("outcome") == "Failed"}
    if len(results) != 8 or failed != ids or sum(row.get("outcome") == "Passed" for row in results) != 2:
        raise RuntimeError("Structural diagnostics changed the selected tests or the assertion outcomes.")
    uid = next(test["uid"] for test in values if test["type"]["methodName"] == "Compare")
    selected = failures("one.trx", "--filter-uid", uid)
    if len(selected) != 1 or selected[0].get("testName") != uid or selected[0].get("outcome") != "Failed":
        raise RuntimeError("A structural UID must select exactly one failing row.")

    dotnet(directory, "build", "--no-restore", "-p:NextUnitCompactRepeats=true")
    compact = json.loads(dotnet(directory, *run, "--list-tests", "json"))["tests"]
    if ({row["uid"]: row["displayName"] for row in compact} != {row["uid"]: row["displayName"] for row in tests}
            or len(compact) != len(tests)):
        raise RuntimeError("Compact generation changed a UID or repeat name.")


SHARED_CASES = """using System;
using System.Collections.Generic;
using System.IO;
using NextUnit;

public sealed class SharedCases
{
    private const string Marker = "sample-private-";

    public static IEnumerable<TestDataRow<string>> Rows()
    {
        Reject("provider");
        yield return new TestDataRow<string>(Marker + "value", displayName: Marker + "row") { Key = "public-key" };
    }

    private static void Reject(string phase)
    {
        if (Environment.GetEnvironmentVariable("FAIL_PHASE") == phase)
            throw new InvalidOperationException(Marker + phase);
    }

    [Before(LifecycleScope.Session)] public static void Start() => Reject("setup");
    [After(LifecycleScope.Session)] public static void End() => Reject("teardown");

    [Test, Skip(Marker + "skip")] public void Pending() { }
    [Test, DisplayName(Marker + "name"), Category(Marker + "category"), Tag(Marker + "tag")]
    public void Good()
    {
        NextUnit.Core.TestContext.Current!.Output.WriteLine(Marker + "passed-output");
    }

    [Test, TestData(nameof(Rows))]
    public void Comparison(string value) => Assert.Equal("other", value, Marker + "assertion");

    [Test, Arguments(Marker + "argument")]
    public void Error(string value)
    {
        var context = NextUnit.Core.TestContext.Current!;
        context.Output.WriteLine(Marker + "output");
        var file = Path.Combine(AppContext.BaseDirectory, Marker + "artifact.txt");
        File.WriteAllText(file, Marker + "contents");
        context.AttachArtifact(file, Marker + "description");
        throw new InvalidOperationException(Marker + "outer", new Exception(value));
    }
}
"""


def check_shared_output(trx, *texts):
    xml = ET.fromstring(trx) if trx else None
    if any("sample-private-" in text or "Calc.cs" in text for text in (trx, *texts)):
        raise RuntimeError("Unexpected details or source location in shared output.")
    if xml is not None and (xml.findall(".//{*}ResultFile") or any(t.text for t in xml.findall(".//{*}StackTrace"))):
        raise RuntimeError("Unexpected stack trace or attachment in shared TRX.")


def check_detailed_trx(text, *extra):
    suffixes = ("outer", "argument", "assertion", "skip", "output", "passed-output", "name", "row", "artifact", *extra)
    xml = ET.fromstring(text)
    if ("Calc.cs" not in text or not xml.findall(".//{*}ResultFile")
            or not any(t.text and t.text.strip() for t in xml.findall(".//{*}StackTrace"))
            or any("sample-private-" + suffix not in text for suffix in suffixes)):
        raise RuntimeError("The detailed TRX control was missing diagnostic data.")


def check_shared_diagnostics(root):
    directory = project(root, "Shared", "NextUnit", source=SHARED_CASES, items="""
        <RuntimeHostConfigurationOption Include="NextUnit.SharedDiagnostics" Value="true" />
    """)
    build(directory)
    # The TRX extension can launch another test process. Each executable needs its own
    # runtime configuration, including the one that demonstrates detailed diagnostics.
    local = project(root, "Detailed", "NextUnit", source=SHARED_CASES)
    build(local)
    flags = ["--no-banner", "--no-ansi", "--progress", "off"]
    marker = "sample-private-"
    uid = "SharedCases.Comparison:SharedCases.Rows[key-public-key]"

    def invoke(*args, private=False, phase=None, code=2, env_setting=None, local_app=False):
        app = local if private or local_app else directory
        binary = app / f"bin/Debug/net10.0/{app.name}.dll"
        env = os.environ.copy()
        env.pop("NEXTUNIT_SHARED_DIAGNOSTICS", None)
        if env_setting is not None:
            env["NEXTUNIT_SHARED_DIAGNOSTICS"] = env_setting
        env["FAIL_PHASE"] = phase or ""
        p = subprocess.run(["dotnet", binary, *flags, *args], cwd=directory, text=True, env=env,
                           stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        if p.returncode != code or (not private and marker in p.stdout):
            raise RuntimeError(f"Unexpected run ({p.returncode}): {p.stdout}")
        return p.stdout

    def check_reports(prefix, private, env_setting=None, local_app=False):
        trx = directory / f"{prefix}.trx"
        page = directory / f"{prefix}.html"
        report = directory / f"{prefix}.json"
        output = invoke("--report-trx", "--report-trx-filename", trx.name, "--results-directory", directory,
                        "--nextunit-html", page, "--nextunit-json", report,
                        private=private, env_setting=env_setting, local_app=local_app)
        texts = [path.read_text(encoding="utf-8-sig") for path in (trx, page, report)]
        for name, text in zip(("console", "trx", "html", "json"), (output, *texts)):
            if (marker in text) != private:
                raise RuntimeError(f"Unexpected diagnostic details in {prefix} {name}.")
        result = json.loads(texts[-1])
        shared = not private
        mode = "true" if shared else "false"
        if (result.get("sharedDiagnostics") is not shared
                or f'<meta name="nextunit-shared-diagnostics" content="{mode}">' not in texts[1]):
            raise RuntimeError("Incorrect report sharing mode.")
        if (("reportPairId" in result) != shared or ("nextunit-report-pair" in texts[1]) != shared):
            raise RuntimeError("Only a shared report pair should carry a pair ID.")
        if (not result["completed"] or "startupFailure" in result or result["summary"] != dict(
                total=4, passed=1, skipped=1, failed=1, errors=1, omittedFailures=0)):
            raise RuntimeError("Shared diagnostics changed the run summary.")
        if any("durationMs" not in row for row in result["failures"]):
            raise RuntimeError("Failure timing was lost.")
        if private:
            check_detailed_trx(texts[0], "category", "tag", "description")
            if any(not row["exceptionType"] or "location" not in row for row in result["failures"]):
                raise RuntimeError("The detailed JSON control was missing diagnostic data.")
        else:
            check_shared_output(texts[0], output, *texts[1:])
            if not all("SharedDiagnostics" in text for text in (output, *texts)):
                raise RuntimeError("Missing notice about omitted diagnostics.")
            if uid not in output or not all(uid in text for text in texts):
                raise RuntimeError("A public selection UID was lost.")
            if any("location" in row or row["exceptionType"] is not None
                   or "SharedDiagnostics" not in row["message"] for row in result["failures"]):
                raise RuntimeError("Shared JSON should omit failure details.")

    check_reports("local", True)
    check_reports("shared", False)
    check_reports("environment", False, env_setting="TRUE", local_app=True)
    invoke("--nextunit-replay", uid, env_setting="0")
    detailed = invoke("--list-tests", "json", code=0, private=True, env_setting="0")
    if marker not in detailed or "Calc.cs" not in detailed:
        raise RuntimeError("Detailed discovery must retain display names and locations.")
    cases = json.loads(invoke("--list-tests", "json", code=0))["tests"]
    if (len(cases) != 4 or uid not in {t["uid"] for t in cases}
            or any(t["uid"] != t["displayName"] or "location" in t for t in cases)):
        raise RuntimeError("Shared discovery must use public IDs and omit file locations.")
    invoke("--nextunit-replay", uid)
    selected = directory / "selected.html"
    invoke("--category", marker + "category", "--nextunit-html", selected,
           "--nextunit-json", directory / "selected.json", code=0)
    page = selected.read_text(encoding="utf-8")
    if "1 result recorded" not in page or "SharedCases.Good" not in page or marker in page:
        raise RuntimeError("The shared category filter must select only the passing case.")
    selected_json = (directory / "selected.json").read_text(encoding="utf-8")
    if marker in selected_json or json.loads(selected_json)["summary"] != dict(
            total=1, passed=1, skipped=0, failed=0, errors=0, omittedFailures=0):
        raise RuntimeError("Unexpected shared category JSON.")

    for extension in ("json", "html"):
        path = directory / f"single.{extension}"
        invoke("--category", marker + "category", f"--nextunit-{extension}", path, code=0)
        content = path.read_text(encoding="utf-8")
        if marker in content or "reportPairId" in content or "nextunit-report-pair" in content:
            raise RuntimeError("Unexpected details or pair ID in a single report.")
        if extension == "json" and json.loads(content).get("sharedDiagnostics") is not True:
            raise RuntimeError("Missing shared mode in a single JSON report.")
        if extension == "html" and '<meta name="nextunit-shared-diagnostics" content="true">' not in content:
            raise RuntimeError("Missing shared mode in a single HTML report.")

    for phase, status in (("provider", "Test discovery failed"), ("setup", "Session setup failed"),
                          ("teardown", "Session teardown failed")):
        for private in (True, False):
            prefix = ("local-" if private else "") + phase
            trx = directory / f"{prefix}.trx"
            page = directory / f"{prefix}.html"
            report = directory / f"{prefix}.json"
            output = invoke("--report-trx", "--report-trx-filename", trx.name, "--results-directory", directory,
                            "--nextunit-html", page, "--nextunit-json", report, private=private, phase=phase, code=10)
            html = page.read_text(encoding="utf-8")
            payload = report.read_text(encoding="utf-8")
            if private:
                if marker + phase not in output:
                    raise RuntimeError(f"No private {phase} failure to compare.")
            else:
                if status + ": Details omitted by NextUnit.SharedDiagnostics." not in output:
                    raise RuntimeError(f"Missing shared {phase} diagnostic.")
                check_shared_output(trx.read_text(encoding="utf-8-sig"), output, html, payload)
            result = json.loads(payload)
            stage = {"provider": "discovery", "setup": "setup", "teardown": None}[phase]
            if (result["completed"] or result.get("startupFailure") != stage
                    or result["sessionFailed"] != (phase == "teardown")):
                raise RuntimeError(f"Incorrect {prefix} failure summary.")
            verdict = status if phase != "teardown" else "Tests and session teardown failed"
            if f"<title>{verdict} · NextUnit</title>" not in html:
                raise RuntimeError(f"Incorrect {prefix} report title.")

    check_report_upload(directory)


def check_report_upload(directory):
    def check(staging, *args, expected=False):
        result = subprocess.run([sys.executable, "-I", ROOT / "samples/check-shared-reports.py", *args],
                                cwd=staging, capture_output=True, text=True)
        if (result.returncode != (0 if expected else 1) or result.stdout
                or (expected and result.stderr) or "sample-private-" in result.stderr
                or (not expected and "Skipping upload." not in result.stderr)):
            raise RuntimeError("Unexpected shared report upload decision or diagnostic.")

    def verify(payload, html, expected=False):
        with tempfile.TemporaryDirectory(dir=directory) as staging:
            if payload is not None:
                (Path(staging) / "run.json").write_text(payload, encoding="utf-8")
            if html is not None:
                (Path(staging) / "run.html").write_text(html, encoding="utf-8")
            check(staging, staging, expected=expected)

    def pair(prefix):
        return tuple((directory / f"{prefix}.{ext}").read_text(encoding="utf-8") for ext in ("json", "html"))

    # A completed run can contain failing tests. Startup and teardown failures are incomplete.
    for name in ("selected", "shared", "environment"):
        verify(*pair(name), expected=True)
    for name in ("local", "provider", "setup", "teardown"):
        verify(*pair(name))

    payload, page = pair("shared")
    private, detailed = pair("local")
    verify(payload, detailed)
    verify(payload, pair("environment")[1])
    shared = '<meta name="nextunit-shared-diagnostics" content="true">'
    verify(payload, page.replace(shared, f"<!--{shared}-->"))
    verify(payload, page.replace(shared, shared + shared.replace("true", "false")))
    verify(payload, page.replace(shared, "").replace("</head>", "</head>" + shared))
    for tag in ("Content-Security-Policy", "nextunit-report-pair", "<body>", "</head>", "Tests failed"):
        verify(payload, page.replace(tag, "other"))
    verify(payload, page.replace("</head>", "<link></head>"))
    verify(private, page)
    verify(None, page)
    verify(payload, None)
    verify(payload, page.split("</main>")[0])
    verify(payload, page.replace("nextunit-shared-diagnostics", "other"))
    verify("sample-private-malformed", page)
    data = json.loads(payload)
    del data["sharedDiagnostics"]
    verify(json.dumps(data), page)
    data["sharedDiagnostics"] = True
    verify(payload.replace('"schema":1', '"schema":1,"schema":1'), page)
    for field, value in (("schema", True), ("schema", 2), ("sharedDiagnostics", 1),
                         ("sharedDiagnostics", "true"), ("sessionFailed", True), ("startupFailure", "setup"),
                         ("reportPairId", None), ("reportPairId", "bad"), ("output", "sample-private-output")):
        verify(json.dumps({**data, field: value}), page)
    counts = data["summary"]
    for field, value in (("total", 8), ("passed", -1), ("skipped", True), ("output", "sample-private-output")):
        verify(json.dumps(dict(data, summary={**counts, field: value})), page)
    verify(json.dumps(dict(data, failures=data["failures"][1:], summary=dict(counts, omittedFailures=1))),
           page, expected=True)
    verify(json.dumps(dict(data, completed=False)), page)
    verify(json.dumps(dict(data, failures=[], summary=dict.fromkeys(data["summary"], 0))), page)
    for key, value in (("message", "sample-private-message"), ("location", {}), ("exceptionType", "Error"),
                       ("stackTrace", "sample-private-stack"), ("uid", {"output": "sample-private-output"}),
                       ("durationMs", -1), ("durationMs", float("nan")), ("durationMs", float("inf")),
                       ("outcome", data["failures"][1]["outcome"])):
        changed = dict(data, failures=[{**data["failures"][0], key: value}, *data["failures"][1:]])
        verify(json.dumps(changed), page)

    with tempfile.TemporaryDirectory(dir=directory) as staging:
        folder = Path(staging)
        (folder / "run.json").write_text(payload, encoding="utf-8")
        (folder / "run.html").write_text(page, encoding="utf-8")
        check(folder)
        check(folder, "")
        check(folder, folder, folder)
        if os.name == "posix":
            (folder / "link").symlink_to(".", target_is_directory=True)
            check(folder, folder / "link")
            for ext in ("html", "json"):
                path = folder / f"run.{ext}"
                other = path.rename(folder / f"other.{ext}")
                path.symlink_to(other.name)
                check(folder, folder)
                path.unlink()
                other.rename(path)


def check_assertions(root):
    source = """using System;
using System.Threading.Tasks;
using NextUnit;
namespace Smoke;
public sealed class ComparisonTests
{
    [Test]
    public async Task CheckAsync()
    {
        int[] left = { 1, 2 };
        int[] right = { 1, 2 };
        Assert.DoesNotContainSubstring("internal:", "INTERNAL: status");
        Assert.ThrowsExactly<AssertionFailedException>(() => Assert.DoesNotContainSubstring("x", "xyz"));
        Assert.DoesNotContain(default, "text");
        Assert.NotEqual(left, right);
        Assert.ThrowsExactly<AssertionFailedException>(() => Assert.NotSequenceEqual(left, right));
        await Assert.ThrowsExactlyAsync<ArgumentNullException>(
            () => Task.FromException(new ArgumentNullException("value")));
    }
}
"""
    directory = project(root, "Comparisons", "NextUnit", source=source, props="""
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>""")
    build(directory)
    dotnet(directory, "run", "--no-build", "--", "--minimum-expected-tests", "1")
    (directory / ".editorconfig").write_text("root = true\n[*.cs]\ndotnet_diagnostic.NU0025.severity = error\n")
    dotnet(directory, "build", "--no-restore", "--no-incremental", failure="NU0025")


def check_executable(root):
    source = """using System;
using System.IO;
using NextUnit;
public class Calc
{
    [Test]
    public void RecordRun() => File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "runs.txt"), "1");
}
"""
    directory = project(
        root, "Standalone", "NextUnit.Platform", source=source, props="<OutputType>Exe</OutputType>",
        items=f'<PackageReference Include="NextUnit.Generator" Version="{VERSION}" PrivateAssets="all" />',
    )
    build(directory)
    assets = json.loads((directory / "obj/project.assets.json").read_text(encoding="utf-8-sig"))
    names = {key.split("/")[0] for key in assets["libraries"]}
    if names != {
        "NextUnit.Core", "NextUnit.Generator", "NextUnit.Platform",
        "Microsoft.Testing.Platform", "Microsoft.Testing.Extensions.TrxReport.Abstractions",
    }:
        raise RuntimeError(f"Unexpected standalone dependencies: {names}")

    # Verify the test body ran, even if the CLI exits successfully without dispatching tests.
    marker = directory / "bin/Debug/net10.0/runs.txt"

    def recorded():
        return marker.read_text() if marker.is_file() else ""

    dotnet(directory, "run", "--no-build", "--", "--minimum-expected-tests", "1")
    if recorded() != "1":
        raise RuntimeError("Direct execution must run the standalone test exactly once.")

    # Exercise the SDK's default VSTest path even on runners configured for MTP.
    sdk = {"version": dotnet(directory, "--version").strip(), "rollForward": "disable"}
    (directory / "global.json").write_text(json.dumps({"sdk": sdk}))
    env = os.environ.copy()
    env.pop("DOTNET_TEST_RUNNER", None)
    legacy = subprocess.run(
        ["dotnet", "test", "--no-build"], cwd=directory, env=env,
        text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
    )
    if (legacy.returncode == 0 or "standalone NextUnit executable requires" not in legacy.stdout
            or recorded() != "1"):
        raise RuntimeError(f"Expected VSTest to reject the standalone executable: {legacy.stdout}")
    excluded = subprocess.run(
        ["dotnet", "test", "--no-build", "-p:IsTestProject=false"], cwd=directory, env=env,
        text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
    )
    if excluded.returncode or recorded() != "1":
        raise RuntimeError(f"Explicit VSTest opt-out must be respected: {excluded.stdout}")
    (directory / "global.json").write_text(json.dumps({
        "sdk": sdk, "test": {"runner": "Microsoft.Testing.Platform"},
    }))
    run = subprocess.run(
        ["dotnet", "test", "--project", "Standalone.csproj", "--no-build", "--minimum-expected-tests", "1"],
        cwd=directory, env=env, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
    )
    if run.returncode or recorded() != "11":
        raise RuntimeError(f"The MTP runner did not execute the standalone test: {run.stdout}")


def check(root):
    check_executable(root)
    check_discovery(root)
    check_replay(root)
    check_descriptor_defaults(root)
    check_isolated_replay(root)
    check_reports(root)
    check_source_limits(root)
    check_structural_diagnostics(root)
    check_shared_diagnostics(root)
    check_index(root, "Indexed", "NextUnit")
    check_index(root, "StandaloneIndex", "NextUnit.Core", "NextUnit.Generator")
    check_assertions(root)

    baseline = project(root, "Baseline", "NextUnit")
    (baseline / "global.json").write_text(json.dumps({
        "sdk": {"version": "10.0.100", "rollForward": "latestPatch"}
    }))
    build(baseline)
    dotnet(baseline, "run", "--no-build", "--", "--minimum-expected-tests", "1")

    combined = project(root, "Combined", "NextUnit", "NextUnit.Generator")
    build(combined)
    dotnet(combined, "run", "--no-build", "--", "--minimum-expected-tests", "1")

    library = project(root, "Library", source="public class Library {}",
                      items='<ProjectReference Include="../Combined/Combined.csproj" />')
    build(library)
    props = json.loads(dotnet(
        library, "msbuild", "-getProperty:OutputType,IsTestProject,IsTestingPlatformApplication"
    ))["Properties"]
    if props["OutputType"] != "Library" or any(
        props[key].lower() == "true" for key in ("IsTestProject", "IsTestingPlatformApplication")
    ):
        raise RuntimeError(f"Transitive test settings leaked into the library: {props}")

    standalone = ("NextUnit.Core", "NextUnit.Generator")
    build(project(root, "Registry", *standalone))
    capped = project(
        root, "Capped", *standalone,
        props="<NextUnitMaxTestCasesPerMethod>1</NextUnitMaxTestCasesPerMethod>",
        source="using NextUnit; public class Calc { [Test, Arguments(1), Arguments(2)] public void Add(int x) {} }",
    )
    build(capped, failure="NEXTUNIT013")

    check_vstest(root)


def check_vstest(root):
    vstest = ("Microsoft.NET.Test.Sdk", "NextUnit.TestAdapter")
    build(project(root, "MissingGenerator", *vstest), failure="NextUnit.TestAdapter requires")
    legacy = project(root, "Legacy", *vstest, "NextUnit.Generator", source=FAILING_TEST)
    build(legacy)
    dotnet(legacy, "test", "--no-build", "--logger", "trx;LogFileName=legacy.trx", failure="Add")
    results = ET.parse(legacy / "TestResults/legacy.trx").findall(".//{*}UnitTestResult")
    if len(results) != 1 or results[0].get("outcome") != "Failed" or "Add" not in results[0].get("testName", ""):
        raise RuntimeError("VSTest must discover and fail the single incorrect assertion.")

    # The legacy host only runs assembly hooks. Session hooks belong to MTP.
    cases = SHARED_CASES.replace("LifecycleScope.Session", "LifecycleScope.Assembly")
    shared = project(root, "LegacyShared", *vstest, "NextUnit.Generator", source=cases)
    build(shared)
    for mode in ("local", "shared"):
        env = os.environ.copy()
        env.pop("NEXTUNIT_SHARED_DIAGNOSTICS", None)
        env.pop("FAIL_PHASE", None)
        if mode == "shared":
            env["NEXTUNIT_SHARED_DIAGNOSTICS"] = "1"
        listing = subprocess.run(["dotnet", "test", "--no-build", "--list-tests"], cwd=shared, env=env,
                                 text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, check=True).stdout
        if mode == "shared":
            check_shared_output("", listing)
            if "SharedCases.Good" not in listing or "[key-public-key]" not in listing:
                raise RuntimeError("Shared VSTest discovery lost the public test identifiers.")
        elif "sample-private-name" not in listing:
            raise RuntimeError("Missing VSTest display name control.")

        for phase, total, failures in (("", 4, 2), ("provider", 0, 0), ("setup", 4, 3), ("teardown", 5, 3)):
            report = shared / "TestResults" / f"{mode}{phase}.trx"
            proc = subprocess.run(["dotnet", "test", "--no-build", "--logger", f"trx;LogFileName={report.name}"],
                                  cwd=shared, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                  env={**env, "FAIL_PHASE": phase})
            if proc.returncode != 1 or (total and not report.is_file()):
                raise RuntimeError(f"Unexpected {mode} VSTest exit {proc.returncode}: {proc.stdout}")
            xml = report.read_text(encoding="utf-8-sig") if report.is_file() else ""
            rows = ET.fromstring(xml).findall(".//{*}UnitTestResult") if xml else []
            if len(rows) != total or sum(row.get("outcome") == "Failed" for row in rows) != failures:
                raise RuntimeError(f"VSTest diagnostics changed the results for {report.name}.")
            if mode == "shared":
                check_shared_output(xml, proc.stdout)
                if "SharedDiagnostics" not in proc.stdout:
                    raise RuntimeError(f"Missing omission notice for {report.name}.")
                if phase == "provider":
                    notice = "Error running tests. Details omitted by NextUnit.SharedDiagnostics."
                    if notice not in proc.stdout or (xml and notice not in xml):
                        raise RuntimeError("Missing VSTest provider failure.")
                for row in rows:
                    if row.get("outcome") == "Failed":
                        message = row.findtext("./{*}Output/{*}ErrorInfo/{*}Message") or ""
                        if "SharedDiagnostics" not in message:
                            raise RuntimeError(f"Missing failure details notice in {report.name}.")
            elif not phase:
                check_detailed_trx(xml)
            elif "sample-private-" + phase not in proc.stdout + xml:
                raise RuntimeError(f"Missing VSTest {phase} failure control.")

    filtered = shared / "TestResults" / "selected.trx"
    selection = subprocess.run(
        ["dotnet", "test", "--no-build", "--filter", "Category~category", "--logger", f"trx;LogFileName={filtered.name}"],
        cwd=shared, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
        env={**os.environ, "NEXTUNIT_SHARED_DIAGNOSTICS": "1", "FAIL_PHASE": ""},
    )
    if selection.returncode or not filtered.is_file():
        raise RuntimeError("VSTest category selection failed in shared mode.")
    text = filtered.read_text(encoding="utf-8-sig")
    check_shared_output(text, selection.stdout)
    selected = ET.fromstring(text).findall(".//{*}UnitTestResult")
    if (len(selected) != 1 or selected[0].get("testName") != "SharedCases.Good"
            or selected[0].get("outcome") != "Passed"):
        raise RuntimeError("VSTest must apply the original filter without publishing the private traits.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--vstest-only", action="store_true")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as temp:
        if args.vstest_only:
            sdk = dotnet(ROOT, "--version").strip()
            (Path(temp) / "global.json").write_text(json.dumps({
                "sdk": {"version": sdk, "rollForward": "disable"}
            }))
            check_vstest(Path(temp))
        else:
            check(Path(temp))
