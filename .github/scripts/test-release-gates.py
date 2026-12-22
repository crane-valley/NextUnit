"""Exercise the release checks without publishing or contacting NuGet."""

from base64 import b64encode
from io import BytesIO
import hashlib
import json
from pathlib import Path
import re
import runpy
import tempfile
import unittest
import xml.etree.ElementTree as ET
import zipfile


scripts = Path(__file__).parent
graph_digest = runpy.run_path(str(scripts / "release-restore.py"))["graph_digest"]
verify = runpy.run_path(str(scripts / "verify-package-metadata.py"))["verify"]
contract = runpy.run_path(str(scripts / "verify-package-contract.py"))


class ReleaseTests(unittest.TestCase):
    def test_graph_includes_transitive_content_and_all_projects(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            solution = root / "Release.slnx"
            solution.write_text('<Solution><Folder><Project Path="Lib/Lib.csproj"/></Folder></Solution>')
            with self.assertRaisesRegex(FileNotFoundError, "Lib/Lib.csproj"):
                graph_digest(solution)
            lock = root / "Lib/packages.lock.json"
            lock.parent.mkdir()

            def digest(content):
                entry = {"type": "Transitive", "resolved": "1.0.0", "contentHash": content}
                lock.write_text(json.dumps({"dependencies": {"net10.0": {"Lib": entry}}}))
                return graph_digest(solution)

            self.assertNotEqual(digest("a"), digest("b"))
            with self.assertRaises(ValueError):
                digest("")

    def test_nuspec_must_identify_the_tag_and_repository(self):
        commit = "a" * 40
        repo = "https://github.com/crane-valley/NextUnit"
        spec = (
            '<package xmlns="urn:test"><metadata><id>NextUnit</id><version>1.0.0</version>'
            f'<repository url="{repo}" commit="{commit}"/></metadata></package>'
        )

        def check(xml, extra=False):
            package = BytesIO()
            with zipfile.ZipFile(package, "w") as archive:
                archive.writestr("NextUnit.nuspec", xml)
                if extra:
                    archive.writestr("other.nuspec", xml)
            verify(package, "NextUnit", "1.0.0", commit)

        check(spec)
        for original in (repo, commit, "1.0.0", "<id>NextUnit"):
            with self.subTest(original=original), self.assertRaises(ValueError):
                check(spec.replace(original, original + "x"))
        with self.assertRaises(ValueError):
            check(spec, extra=True)


class PackageContractTests(unittest.TestCase):
    def test_nuget_readme_links_are_absolute_and_follow_the_release(self):
        readme = (contract["ROOT"] / "NUGET_README.md").read_text(encoding="utf-8")
        version = contract["package_versions"]()["NextUnit"]
        links = re.findall(r"\]\(([^)]*)\)", readme)
        self.assertIn(f"https://github.com/crane-valley/NextUnit/blob/v{version}/docs/GETTING_STARTED.md", links)
        for link in links:
            with self.subTest(link=link):
                self.assertTrue(link.startswith("https://"))
                target = re.match(r"https://github\.com/crane-valley/NextUnit/(?:blob|tree)/([^/#?]+)", link)
                if target:
                    self.assertEqual(target.group(1), f"v{version}")

    def test_archive_rejects_unexpected_payloads_dependencies_and_missing_files(self):
        versions = contract["package_versions"]()
        package = "NextUnit.Core"
        contents = [
            "[Content_Types].xml", "_rels/.rels", "README.md",
            "package/services/metadata/core-properties/nuget.psmdcp",
            "lib/net10.0/NextUnit.Core.dll", "lib/net10.0/NextUnit.Core.xml",
        ]

        canonical = (contract["ROOT"] / "NUGET_README.md").read_bytes()

        def check(files, dependency="", readme="README.md", content=canonical):
            spec = (
                '<package xmlns="urn:test"><metadata><id>NextUnit.Core</id>'
                f'<version>{versions[package]}</version><readme>{readme}</readme>'
                f'<dependencies><group targetFramework="net10.0">{dependency}</group></dependencies></metadata></package>'
            )
            data = BytesIO()
            with zipfile.ZipFile(data, "w") as archive:
                archive.writestr("NextUnit.Core.nuspec", spec)
                for name in files:
                    archive.writestr(name, content if name == "README.md" else b"fixture")
            contract["verify_archive"](data, package, versions)

        check(contents)
        with self.assertRaisesRegex(ValueError, "NUGET_README.md"):
            check(contents, content=b"[Guide](docs/GETTING_STARTED.md)")
        with self.assertRaisesRegex(ValueError, "readme"):
            check(contents, readme="OTHER.md")
        for extra in ("analyzers/dotnet/cs/Extra.dll", "buildTransitive/Extra.targets", "lib/net10.0/Extra.dll"):
            with self.subTest(extra=extra), self.assertRaisesRegex(ValueError, "unexpected"):
                check(contents + [extra])
        with self.assertRaisesRegex(ValueError, "missing"):
            check(contents[:-2])
        with self.assertRaisesRegex(ValueError, "dependencies"):
            check(contents, '<dependency id="Extra" version="1.0.0"/>')
        with self.assertRaisesRegex(ValueError, "unexpected"):
            contract["match"]("files", contents, contents + [contents[0]])

    def test_checks_target_framework_shared_frameworks_and_asset_flow(self):
        versions = contract["package_versions"]()
        package = "NextUnit.TestAdapter"
        dependencies = "".join(
            f'<dependency id="{name}" version="{versions[name]}" exclude="Build,Analyzers"/>'
            for name in ("NextUnit.Core", "Microsoft.TestPlatform.ObjectModel")
        )
        fixture = (
            f'<metadata><dependencies><group targetFramework="net10.0">{dependencies}</group>'
            '</dependencies></metadata>'
        )

        def check(xml):
            contract["verify_dependencies"](ET.fromstring(xml), package, versions)

        check(fixture)
        check(fixture.replace("Build,Analyzers", "Analyzers, Build"))
        with self.assertRaisesRegex(ValueError, "framework groups.*net9.0"):
            check(fixture.replace("</dependencies>", '<group targetFramework="net9.0"/></dependencies>'))
        for name, source in (
            ("target", fixture.replace("net10.0", "net9.0")),
            ("include", fixture.replace('exclude="Build,Analyzers"', 'include="All"')),
            ("exclude", fixture.replace("Build,Analyzers", "Build")),
            ("unscoped", f"<metadata><dependencies>{dependencies}</dependencies></metadata>"),
        ):
            with self.subTest(name=name), self.assertRaisesRegex(ValueError, "dependencies"):
                check(source)
        with self.assertRaisesRegex(ValueError, "frameworkReference.*Microsoft.AspNetCore.App"):
            check(fixture.replace("</metadata>",
                                  '<frameworkReferences><group targetFramework="net10.0">'
                                  '<frameworkReference name="Microsoft.AspNetCore.App"/>'
                                  '</group></frameworkReferences></metadata>'))

    def test_empty_and_duplicate_groups_change_the_consumer_contract(self):
        versions = contract["package_versions"]()

        def check(package, *frameworks):
            groups = "".join(f'<group targetFramework="{framework}"/>' for framework in frameworks)
            metadata = ET.fromstring(f"<metadata><dependencies>{groups}</dependencies></metadata>")
            contract["verify_dependencies"](metadata, package, versions)

        check("NextUnit.Core", "net10.0")
        check("NextUnit.Generator")
        check("NextUnit.Templates", ".NETStandard2.0")
        for package, groups in (
            ("NextUnit.Core", ("net10.0", "net9.0")),
            ("NextUnit.Core", ("net10.0", "net10.0")),
            ("NextUnit.Core", ()),
            ("NextUnit.Generator", ("net10.0",)),
            ("NextUnit.Templates", ("net10.0",)),
        ):
            with self.subTest(package=package, groups=groups), self.assertRaisesRegex(ValueError, "framework groups"):
                check(package, *groups)

    def test_default_project_rejects_graph_drift_and_a_cached_copy_of_the_same_version(self):
        versions = contract["package_versions"]()
        verify_consumer = contract["verify_consumer"]
        names = {
            "NextUnit", "NextUnit.Core", "NextUnit.Platform",
            "Microsoft.Testing.Platform", "Microsoft.Testing.Platform.MSBuild",
            "Microsoft.Testing.Extensions.TrxReport", "Microsoft.Testing.Extensions.TrxReport.Abstractions",
        }
        libraries = {}
        with tempfile.TemporaryDirectory() as temporary:
            directory = Path(temporary)
            for name in names:
                data = name.encode()
                (directory / f"{name}.{versions[name]}.nupkg").write_bytes(data)
                libraries[f"{name}/{versions[name]}"] = {
                    "type": "package", "sha512": b64encode(hashlib.sha512(data).digest()).decode("ascii"),
                }
            assets = {
                "project": {"frameworks": {"net10.0": {
                    "dependencies": {"NextUnit": {}}, "frameworkReferences": {"Microsoft.NETCore.App": {}},
                }}},
                "libraries": libraries,
                "targets": {"net10.0": {key: {} for key in libraries}},
            }
            verify_consumer(assets, versions, directory)
            frameworks = assets["project"]["frameworks"]["net10.0"]["frameworkReferences"]
            frameworks["Microsoft.AspNetCore.App"] = {}
            with self.assertRaisesRegex(ValueError, "shared frameworks.*unexpected"):
                verify_consumer(assets, versions, directory)
            del frameworks["Microsoft.AspNetCore.App"]
            libraries["Extra/1.0.0"] = {"type": "package"}
            with self.assertRaisesRegex(ValueError, "restored libraries"):
                verify_consumer(assets, versions, directory)
            del libraries["Extra/1.0.0"]
            target = assets["targets"]["net10.0"]
            old = "Microsoft.Testing.Platform/" + versions["Microsoft.Testing.Platform"]
            target["Microsoft.Testing.Platform/0.0.0"] = target.pop(old)
            with self.assertRaisesRegex(ValueError, "target libraries"):
                verify_consumer(assets, versions, directory)
            target[old] = target.pop("Microsoft.Testing.Platform/0.0.0")
            for name in ("NextUnit", "NextUnit.Core", "NextUnit.Platform"):
                archive = directory / f"{name}.{versions[name]}.nupkg"
                archive.write_bytes(b"same version, different contents")
                with self.subTest(name=name), self.assertRaisesRegex(ValueError, "local bytes"):
                    verify_consumer(assets, versions, directory)
                archive.write_bytes(name.encode())


if __name__ == "__main__":
    unittest.main()
