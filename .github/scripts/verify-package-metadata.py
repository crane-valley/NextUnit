"""Verify the source metadata before publication and after repository signature verification."""

import re
import sys
import xml.etree.ElementTree as ET
import zipfile


def single(elements, name):
    if len(elements) != 1:
        raise ValueError(f"Expected exactly one {name}")
    return elements[0]


def verify(path, package, version, commit):
    if not re.fullmatch("[0-9a-f]{40}", commit):
        raise ValueError("Expected a full tag commit")
    with zipfile.ZipFile(path) as archive:
        spec = single([p for p in archive.namelist() if p.lower().endswith(".nuspec")], "nuspec")
        if "/" in spec or "\\" in spec:
            raise ValueError("Expected a root nuspec")
        metadata = single(ET.fromstring(archive.read(spec)).findall("{*}metadata"), "metadata")
    for key, expected in (("id", package), ("version", version)):
        if single(metadata.findall("{*}" + key), key).text != expected:
            raise ValueError(f"Unexpected {key} for {package} {version}")
    source = single(metadata.findall("{*}repository"), "repository")
    if source.get("url") != "https://github.com/crane-valley/NextUnit" or source.get("commit") != commit:
        raise ValueError(f"Repository metadata for {package} does not match tag v{version} at {commit}")


if __name__ == "__main__":
    verify(*sys.argv[1:])
