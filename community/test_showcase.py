# SPDX-License-Identifier: MIT
import json
from pathlib import Path
import shutil
import tempfile
import unittest
from unittest.mock import patch
from zipfile import ZipFile

if __package__:
    from . import showcase
else:
    import showcase


class DirectoryTests(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory()
        self.addCleanup(work.cleanup)
        self.folder = Path(work.name)
        self.file = self.folder / "projects.json"
        self.item = json.loads((showcase.HERE / "projects.json").read_text(encoding="utf-8"))[0]

    def load(self, entries):
        self.file.write_text(json.dumps(entries), encoding="utf-8")
        return showcase.load_projects(self.file)

    def test_published_links_stay_in_the_reviewed_revision(self):
        for project in showcase.load_projects():
            prefix = f"{project['repository']}/blob/{project['revision']}/"
            for key in ("source", "guide", "license_url"):
                self.assertTrue(project[key].startswith(prefix))
            self.assertTrue(project["source"].endswith(".arcticc"))
            self.assertNotIn("<", project["summary"])
            self.assertNotIn("<", project["summary_sl"])

    def test_external_project_with_unicode_and_heading(self):
        entry = dict(self.item, kind="community", repository="https://github.com/example/project",
                     source="src/primer številke.arcticc", guide="README.md#tests")
        result, = self.load([entry])
        prefix = f"{entry['repository']}/blob/{entry['revision']}/"
        self.assertEqual(result["source"], prefix + "src/primer%20%C5%A1tevilke.arcticc")
        self.assertEqual(result["guide"], prefix + "README.md#tests")

    def test_bundled_downloads_and_demo_source(self):
        # Keep these tests runnable from community.zip, which omits the SDK.
        for path in showcase.DEMOS:
            file = self.folder / path
            file.parent.mkdir(parents=True, exist_ok=True)
            file.write_text(f'print("{path}");', encoding="utf-8")
        with patch.object(showcase, "HERE", self.folder / "community"):
            projects = showcase.catalog()
        self.assertEqual({p["category"] for p in projects}, {"app", "game"})
        self.assertEqual({p["template"] for p in projects if "template" in p},
                         {"game", "desktop", "microcontroller"})
        demos = [p for p in projects if "demo" in p]
        self.assertEqual(len(demos), len(showcase.DEMOS))
        for project in demos:
            path = project["source"].split("/blob/" + project["revision"] + "/")[1]
            self.assertIn(path, showcase.DEMOS)
            self.assertEqual(project["demo"], f'print("{path}");')
            self.assertEqual(project["bundle"], "sdk")

    def test_external_project_cannot_enable_demos_or_local_downloads(self):
        # A submitted path or ID can match a bundled one. Never read or run it.
        for source in (showcase.DEMOS[0], "Examples/starters/game/main.arcticc"):
            project = dict(self.item, kind="community", repository="https://github.com/example/game",
                           source=source)
            reviewed = self.load([project])
            with patch.object(showcase, "load_projects", return_value=reviewed):
                result, = showcase.catalog()
                self.assertFalse({"template", "bundle", "demo"}.intersection(result))

    def test_broken_metadata_and_offsite_links(self):
        invalid = (
            {"id": "../x"}, {"summary_sl": ""}, {"name": None}, {"name_sl": ""},
            {"license": "ask author"}, {"category": "other"}, {"demo": "print(42);"},
            {"template": "game"}, {"bundle": "//outside.example/archive"},
            {"repository": "https://github.com@other.example/team/repo"},
            {"repository": "https://github.com/owner/.."},
            {"repository": "https://github.com/zannx/ArcticC/tree/master"},
            {"source": "src/main.txt"}, {"revision": "main"}, {"source": "src/../main.arcticc"},
            {"source": "%2e%2e/main.arcticc"}, {"guide": "//other.example/guide"},
            {"guide": "README.md#bad/anchor"}, {"license_url": "javascript:alert(1)"},
            {"source": "C:\\main.arcticc"}, {"kind": "unknown"}, {"unexpected": True},
            {"kind": "community", "repository": "https://github.com/ZANNX/sample"},
        )
        for change in invalid:
            with self.subTest(change=change), self.assertRaises(ValueError):
                self.load([self.item | change])

    def test_missing_and_duplicate_entries(self):
        for data in ([], {}, [{}], [self.item, self.item],
                     [self.item, self.item | {"id": "copy", "revision": "a" * 40}]):
            with self.subTest(data=data), self.assertRaises(ValueError):
                self.load(data)
        self.file.write_text('[{"id": "first", "id": "second"}]', encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "Duplicate project field"):
            showcase.load_projects(self.file)

    def test_reproducible_starter_includes_workflow_and_notice(self):
        root = self.folder / "starter"
        for path in showcase.starter_files():
            copy = root / path.relative_to(showcase.HERE / "starter")
            copy.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(path, copy)
        first = self.folder / "first.zip"
        second = self.folder / "second.zip"
        showcase.build_starter(first)
        (root / ".env").write_text("private", encoding="utf-8")
        (root / ".github/workflows/local.yml").write_text("local", encoding="utf-8")
        (root / "main.arcticc").write_text((root / "main.arcticc").read_text(encoding="utf-8"),
                                           encoding="utf-8", newline="\r\n")
        with patch.object(showcase, "HERE", self.folder):
            showcase.build_starter(second)
        self.assertEqual(first.read_bytes(), second.read_bytes())
        with ZipFile(first) as archive:
            self.assertEqual(archive.namelist(), [f"arcticc-starter/{name}" for name in showcase.STARTER_FILES])
            self.assertEqual(archive.read("arcticc-starter/LICENSE"), (showcase.HERE / "LICENSE").read_bytes())
            self.assertIn(b"arcticc test tests", archive.read("arcticc-starter/.github/workflows/arcticc.yml"))
        with self.assertRaises(FileExistsError):
            showcase.build_starter(first)

    def test_missing_starter_file_does_not_leave_an_archive(self):
        output = self.folder / "empty.zip"
        with patch.object(showcase, "HERE", self.folder), self.assertRaises(FileNotFoundError):
            showcase.build_starter(output)
        self.assertFalse(output.exists())
