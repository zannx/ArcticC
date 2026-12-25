"""Offline checks for staging safety and public search accounting."""

import contextlib
import io
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import adoption
import stage


class PreparationTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name).resolve()
        for relative in (stage.TEST, stage.LANGUAGES, stage.SAMPLES):
            (self.root / relative).parent.mkdir(parents=True, exist_ok=True)
        self.languages = self.root / stage.LANGUAGES
        self.languages.write_bytes(b"---\nArc:\n  type: programming\nArkTS:\n  type: programming\n")
        (self.root / stage.TEST).write_bytes(b"class TestBlob\n  def test_language\n  end\nend\n")

    def test_preview_and_local_apply(self):
        before = self.languages.read_bytes()
        edits = stage.plan(self.root)
        self.assertEqual(self.languages.read_bytes(), before)
        self.assertFalse((self.root / stage.SAMPLES).exists())
        self.assertEqual(len(edits), 2 + len(stage.EXPECTED))
        with patch("stage.subprocess.run") as git:
            git.return_value.stdout = b""
            stage.apply(self.root, edits)
        result = self.languages.read_text(encoding="utf-8")
        self.assertLess(result.index("Arc:"), result.index("ArcticC:"))
        self.assertLess(result.index("ArcticC:"), result.index("ArkTS:"))
        self.assertNotIn("language_id", result)
        for name in stage.EXPECTED:
            self.assertIn(name, (self.root / stage.TEST).read_text(encoding="utf-8"))
            self.assertTrue((self.root / stage.SAMPLES / name).is_file())
        with self.assertRaises(ValueError):
            stage.plan(self.root)

    def test_dry_run_prints_patch(self):
        output = io.StringIO()
        with patch("sys.argv", ["stage.py", str(self.root)]), contextlib.redirect_stdout(output):
            stage.main()
        self.assertIn("+++ b/lib/linguist/languages.yml", output.getvalue())
        self.assertIn("+ArcticC:", output.getvalue())
        self.assertFalse((self.root / stage.SAMPLES).exists())

    def test_rejects_conflict_or_unknown_layout(self):
        for extra in ('  - ".arcticc"\n', "  tm_scope: source.arcticc\n", "ArcticC:\n"):
            self.languages.write_text("Arc:\nArkTS:\n" + extra, encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "Existing"):
                stage.plan(self.root)
        self.languages.write_bytes(b"Arc:\nArctic:\nArkTS:\n")
        with self.assertRaisesRegex(ValueError, "ordering"):
            stage.plan(self.root)

    def test_dirty_target_is_untouched(self):
        old = self.languages.read_bytes()
        with patch("stage.subprocess.run") as git, self.assertRaisesRegex(ValueError, "local changes"):
            git.return_value.stdout = b" M test/test_blob.rb"
            stage.apply(self.root, stage.plan(self.root))
        self.assertFalse((self.root / stage.SAMPLES).exists())
        self.assertEqual(old, self.languages.read_bytes())


class AdoptionTests(unittest.TestCase):
    @staticmethod
    def item(name, path="a.arcticc", sha="same", **flags):
        repo = {"private": False, "fork": False, "full_name": name, **flags}
        return {"repository": repo, "path": path, "sha": sha}

    def test_filters_public_nonfork_and_deduplicates(self):
        items = [self.item("Owner/Project"), self.item("owner/project"),
                 self.item("other/one"), self.item("other/one", "second.arcticc", "different"),
                 self.item("other/two"), self.item("forked/repo", fork=True),
                 self.item("hidden/repo", private=True), self.item("hidden/two", visibility="internal"),
                 self.item("unknown/repo", private=None), self.item("wrong/repo", "a.arcticc.txt")]
        result = adoption.summarize([dict(items=items, total_count=len(items), incomplete_results=False)], ["OWNER"])
        self.assertFalse(result["rest_incomplete"])
        self.assertEqual(result["public_nonfork_sample"]["files"], 4)
        self.assertEqual(result["public_nonfork_sample"]["distinct_file_contents"], 2)
        self.assertEqual(result["remaining_sample"]["files_by_owner"], {"other": 3})
        self.assertEqual(result["remaining_sample"]["repositories"], 2)
        self.assertNotIn("hidden", str(result))

    def test_cap_and_timeout_mark_results_incomplete(self):
        def fetch(number):
            return dict(items=[self.item(f"owner/p{number}")], total_count=2001, incomplete_results=False)
        pages = list(adoption.search(fetch))
        self.assertEqual(len(pages), 10)
        result = adoption.summarize(pages, [])
        self.assertTrue(result["rest_incomplete"])
        self.assertTrue(result["rest_result_cap_exceeded"])
        self.assertTrue(adoption.summarize([dict(items=[], total_count=0, incomplete_results=True)], [])["rest_incomplete"])

    def test_failed_search_never_looks_like_zero(self):
        with patch("adoption.HTTPSConnection") as api, self.assertRaisesRegex(ValueError, "authentication"):
            api.return_value.getresponse.return_value.status = 401
            adoption.fetch_page(1)


if __name__ == "__main__":
    unittest.main()
