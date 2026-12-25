import json
import tempfile
from pathlib import Path
import unittest

from people import directory, PROFILES


class ProfileTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.file = Path(tmp.name) / "people.json"
        self.row = dict(owner="snow", bio="Builds games", bio_sl="Razvija igre", tasks=[])
        self.project = dict(id="ice", repository="https://github.com/Snow/ice")
        self.lib = dict(name="plot", author="Snow", repository="https://github.com/snow/plot")

    def build(self, *rows):
        self.file.write_text(json.dumps(rows), encoding="utf-8")
        return directory([self.project], [self.lib, self.lib], self.file)

    def test_merge_and_deduplicate_releases(self):
        self.assertEqual(self.build(), [dict(owner="Snow", projects=["ice"], libraries=["plot"], tasks=[])])
        self.assertEqual(self.build(self.row)[0]["bio_sl"], "Razvija igre")

    def test_profiles_are_bound_to_actual_accounts(self):
        for rows in [(self.row, self.row), (dict(self.row, owner="other"),),
                     (dict(self.row, website="https://example.com"),), (dict(self.row, bio=""),)]:
            with self.assertRaises(ValueError):
                self.build(*rows)
        self.lib["author"] = "elsewhere"
        with self.assertRaises(ValueError):
            self.build()

    def test_tasks_need_a_reviewed_project_and_both_languages(self):
        task = json.loads(PROFILES.read_text(encoding="utf-8"))[0]["tasks"][0]
        self.assertNotEqual(task["project"], "ice")
        valid = dict(task, project="ice")
        self.assertEqual(self.build(dict(self.row, tasks=[valid]))[0]["tasks"], [valid])
        for tasks in [[task], [valid, valid], [dict(valid, detail_sl="")], [dict(valid, area="unknown")]]:
            with self.assertRaises(ValueError):
                self.build(dict(self.row, tasks=tasks))
