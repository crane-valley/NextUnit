"""Pin the release SDK and compare the resolved packages of every solution project."""

import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import xml.etree.ElementTree as ET


def graph_digest(solution):
    graph = {}
    root = Path(solution).parent
    for node in ET.parse(solution).iter("Project"):
        path = node.attrib["Path"]
        lock_path = root / Path(path).parent / "packages.lock.json"
        if not lock_path.is_file():
            raise FileNotFoundError(f"No lock file for {path} after restore. Expected {lock_path}")
        lock = json.loads(lock_path.read_bytes())
        graph[path] = lock["dependencies"]
        for packages in graph[path].values():
            for name, entry in packages.items():
                if entry["type"] != "Project" and not (entry.get("resolved") and entry.get("contentHash")):
                    raise ValueError(f"Missing version or content hash for {name} in {path}")
    if not graph or not any(graph.values()):
        raise ValueError("Missing release graph")
    return hashlib.sha256(json.dumps(graph, sort_keys=True).encode()).hexdigest()


def dotnet(*args):
    return subprocess.check_output(["dotnet", *args], text=True).strip()


def restore(expected_sdk=None, expected_digest=None):
    if (expected_sdk is None) != (expected_digest is None):
        raise ValueError("Supply the build SDK and digest together")
    if expected_sdk is None:
        expected_sdk = os.environ.get("RELEASE_SDK")
        if os.environ.get("GITHUB_ACTIONS") == "true" and not expected_sdk:
            raise ValueError("Missing SDK version from setup-dotnet")
    if expected_sdk is None:
        installed = re.findall(r"^10\.0\.(\d+) ", dotnet("--list-sdks"), re.MULTILINE)
        if not installed:
            raise ValueError("Release builds require an installed stable .NET 10.0 SDK")
        expected_sdk = f"10.0.{max(map(int, installed))}"
    if not re.fullmatch(r"10\.0\.\d+", expected_sdk):
        raise ValueError("Expected an exact .NET 10 SDK")
    settings = Path("global.json")
    config = json.loads(settings.read_bytes())
    config["sdk"] = {"version": expected_sdk, "rollForward": "disable"}
    settings.write_text(json.dumps(config))
    if dotnet("--version") != expected_sdk:
        raise ValueError("Unexpected release SDK")

    solution = "NextUnit.slnx"
    subprocess.run([
        "dotnet", "restore", solution, "--use-lock-file", "--source", "https://api.nuget.org/v3/index.json"
    ], check=True)
    digest = graph_digest(solution)
    print(f"SDK {expected_sdk}, package graph SHA-256 {digest}")
    if expected_digest is not None and digest != expected_digest:
        raise ValueError("Smoke restore differs from the release build")
    return expected_sdk, digest


def main():
    output_path = os.environ.get("GITHUB_OUTPUT")
    if not output_path:
        if os.environ.get("GITHUB_ACTIONS") == "true":
            raise ValueError("Cannot pass the release SDK and digest without GITHUB_OUTPUT")
        # Leave the SDK pinned for subsequent workflow steps only in CI.
        settings = Path("global.json")
        original = settings.read_bytes()
        try:
            restore(*sys.argv[1:])
        finally:
            settings.write_bytes(original)
        return
    expected_sdk, digest = restore(*sys.argv[1:])
    with open(output_path, "a") as output:
        print(f"sdk={expected_sdk}", file=output)
        print(f"digest={digest}", file=output)


if __name__ == "__main__":
    main()
