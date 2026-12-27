"""Check the local NuGet payloads and the default net10.0 consumer before running its tests."""

import argparse
from base64 import b64encode
from collections import Counter
import hashlib
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET
import zipfile


ROOT = Path(__file__).resolve().parents[2]
PACKAGES = ROOT / "artifacts/packages"
TEMPLATE = "NextUnit.Templates"
GENERATOR = "analyzers/dotnet/cs/NextUnit.Generator.dll"
INDEX_TOOL = [f"tools/net10.0/NextUnit.TestIndex.{ext}" for ext in ("dll", "deps.json", "runtimeconfig.json")]
PLATFORM = "Microsoft.Testing.Platform"
TRX = "Microsoft.Testing.Extensions.TrxReport"

DEPENDENCIES = {
    "NextUnit": ("NextUnit.Core", "NextUnit.Platform", TRX, PLATFORM + ".MSBuild"),
    "NextUnit.Core": (),
    "NextUnit.Platform": ("NextUnit.Core", TRX + ".Abstractions", PLATFORM),
    "NextUnit.Generator": (),
    "NextUnit.TestAdapter": ("NextUnit.Core", "Microsoft.TestPlatform.ObjectModel"),
    "NextUnit.AspNetCore": ("NextUnit.Core", "Microsoft.AspNetCore.Mvc.Testing"),
    TEMPLATE: (),
}

DEFAULT_PACKAGES = (
    "NextUnit", "NextUnit.Core", "NextUnit.Platform",
    PLATFORM, PLATFORM + ".MSBuild", TRX, TRX + ".Abstractions",
)


def package_versions():
    version = ET.parse(ROOT / "Directory.Build.props").findtext(".//Version")
    if not version:
        raise ValueError("Missing NextUnit version")
    versions = {name: version for name in DEPENDENCIES}
    external = {name for group in DEPENDENCIES.values() for name in group} - versions.keys()
    central = ET.parse(ROOT / "Directory.Packages.props")
    for name in external:
        entries = central.findall(f".//PackageVersion[@Include='{name}']")
        if len(entries) != 1 or not entries[0].get("Version"):
            raise ValueError(f"Expected one central version for {name}")
        versions[name] = entries[0].get("Version")
    return versions


def payload(package):
    if package == "NextUnit":
        return [
            GENERATOR, *INDEX_TOOL, "analyzers/dotnet/cs/NextUnit.Analyzers.dll",
            "build/NextUnit.props", "buildMultiTargeting/NextUnit.props", "buildTransitive/NextUnit.targets",
        ]
    if package == "NextUnit.Generator":
        return [GENERATOR, *INDEX_TOOL, "build/NextUnit.Generator.props"]
    if package == TEMPLATE:
        return ["content/templates/NextUnit-CSharp/" + filename for filename in (
            "Company.TestProject1.csproj.template", "UnitTest1.cs", "NextUnit.globalconfig", "global.json.template",
            ".template.config/template.json", ".template.config/dotnetcli.host.json",
        )]
    files = [f"lib/net10.0/{package}.{ext}" for ext in ("dll", "xml")]
    if package == "NextUnit.TestAdapter":
        files.extend(["build/NextUnit.TestAdapter.props", "build/NextUnit.TestAdapter.targets"])
    return files


def match(label, expected, actual):
    # Counts matter. Two entries with the same path can produce different results across ZIP readers.
    expected, actual = Counter(expected), Counter(actual)
    if expected != actual:
        differences = []
        if expected - actual:
            differences.append(f"missing {list((expected - actual).elements())}")
        if actual - expected:
            differences.append(f"unexpected {list((actual - expected).elements())}")
        raise ValueError(f"{label}: {', '.join(differences)}")


def asset_flags(value):
    return tuple(sorted(flag.strip().lower() for flag in value.split(",") if flag.strip()))


def verify_dependencies(metadata, package, versions):
    # A shared framework can become mandatory without adding a single NuGet package.
    for tag in ("frameworkReference", "frameworkAssembly"):
        match(f"{package} {tag}", [], [node.attrib.get("name") or node.attrib.get("assemblyName")
                                       for node in metadata.findall(".//{*}" + tag)])

    expected = []
    for name in DEPENDENCIES[package]:
        include, exclude = ("All", "") if package == "NextUnit" else ("", "Build,Analyzers")
        expected.append(("net10.0", name, versions[name], asset_flags(include), asset_flags(exclude)))

    # An empty group still participates in NuGet framework selection.
    groups = metadata.findall("{*}dependencies/{*}group")
    expected_targets = {
        "NextUnit.Generator": [],
        TEMPLATE: [".NETStandard2.0"],
    }.get(package, ["net10.0"])
    match(f"{package} dependencies: framework groups", expected_targets,
          [group.get("targetFramework") for group in groups])

    actual = []
    for group in groups:
        for node in group.findall("{*}dependency"):
            actual.append((
                group.get("targetFramework"), node.get("id"), node.get("version"),
                asset_flags(node.get("include", "")), asset_flags(node.get("exclude", "")),
            ))
    if len(actual) != len(metadata.findall(".//{*}dependency")):
        raise ValueError(f"{package} has dependencies outside the expected framework groups")
    match(f"{package} dependencies", expected, actual)


def verify_archive(path, package, versions):
    spec = f"{package}.nuspec"
    expected = [spec, "[Content_Types].xml", "_rels/.rels", "README.md", *payload(package)]
    with zipfile.ZipFile(path) as archive:
        files = archive.namelist()
        properties = [path for path in files if re.fullmatch(
            r"package/services/metadata/core-properties/(?:nuget|[a-fA-F0-9]{32})\.psmdcp", path
        )]
        if len(properties) != 1:
            raise ValueError(f"{package} must contain one NuGet core properties entry")
        match(f"{package} files", expected + properties, files)
        metadata, = ET.fromstring(archive.read(spec)).findall("{*}metadata")
        if archive.read("README.md") != (ROOT / "NUGET_README.md").read_bytes():
            raise ValueError(f"{package} must ship NUGET_README.md as README.md")

    for key, value in (("id", package), ("version", versions[package]), ("readme", "README.md")):
        match(f"{package} {key}", [value], [node.text for node in metadata.findall("{*}" + key)])
    verify_dependencies(metadata, package, versions)


def verify_consumer(assets, versions, packages):
    # Check the ordinary generated project, without a RID, an AOT toolchain or optional integrations.
    targets = assets["targets"]
    libraries = assets["libraries"]
    framework = assets["project"]["frameworks"]["net10.0"]
    match("direct references", ["NextUnit"], framework["dependencies"].keys())
    match("shared frameworks", ["Microsoft.NETCore.App"], framework["frameworkReferences"].keys())
    match("target frameworks", ["net10.0"], targets.keys())
    ids = [f"{name}/{versions[name]}" for name in DEFAULT_PACKAGES]
    match("restored libraries", ids, libraries.keys())
    match("target libraries", ids, targets["net10.0"].keys())
    for name in DEFAULT_PACKAGES:
        key = f"{name}/{versions[name]}"
        if libraries[key]["type"] != "package":
            raise ValueError(f"Unexpected library type for {key}")
        if name in DEPENDENCIES:
            archive = packages / f"{name}.{versions[name]}.nupkg"
            digest = b64encode(hashlib.sha512(archive.read_bytes()).digest()).decode("ascii")
            if libraries[key]["sha512"] != digest:
                raise ValueError(f"Restored package does not match local bytes for {key}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--libraries", action="store_true", help="Check the six non-template archives.")
    mode.add_argument("--template", action="store_true", help="Check the template archive.")
    mode.add_argument("--assets", type=Path, help="Check the default project's project.assets.json.")
    args = parser.parse_args()
    versions = package_versions()
    if args.assets:
        verify_consumer(json.loads(args.assets.read_text(encoding="utf-8-sig")), versions, PACKAGES)
        print(f"Verified {len(DEFAULT_PACKAGES)} resolved packages and local NextUnit package hashes.")
    else:
        for package in DEPENDENCIES:
            if (args.libraries and package == TEMPLATE) or (args.template and package != TEMPLATE):
                continue
            verify_archive(PACKAGES / f"{package}.{versions[package]}.nupkg", package, versions)
            print(f"Verified {package} files and dependencies.")
