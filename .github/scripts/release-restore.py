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
        lock = json.loads((root / Path(path).parent / "packages.lock.json").read_bytes())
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
        installed = re.findall(r"^10\.0\.(\d+) ", dotnet("--list-sdks"), re.MULTILINE)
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
    with open(os.environ["GITHUB_OUTPUT"], "a") as output:
        print(f"sdk={expected_sdk}", file=output)
        print(f"digest={digest}", file=output)


if __name__ == "__main__":
    restore(*sys.argv[1:])
