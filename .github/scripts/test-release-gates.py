"""Exercise the release checks without publishing or contacting NuGet."""

from io import BytesIO
import json
from pathlib import Path
import runpy
import tempfile
import unittest
import zipfile


scripts = Path(__file__).parent
graph_digest = runpy.run_path(str(scripts / "release-restore.py"))["graph_digest"]
verify = runpy.run_path(str(scripts / "verify-package-metadata.py"))["verify"]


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


if __name__ == "__main__":
    unittest.main()
