# SPDX-License-Identifier: MIT
"""Round 150 uses the offline scorer and publishes only reviewed results."""

import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

if __package__:
    from .contest import relay_cup as cup, score
else:
    from contest import relay_cup as cup, score


def submission():
    tasks = score.inputs(150)
    return {"round": 150, "answers": {
        task: [score.expected(task, case) for case in cases]
        for task, cases in tasks.items()
    }}


class RelayCupTests(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory()
        self.addCleanup(work.cleanup)
        self.root = Path(work.name)
        self.roster = self.root / "review.json"
        self.roster.write_bytes(cup.encode({"round": 150, "entries": []}))
        self.entry = self.root / "team-7.json"
        self.entry.write_bytes(cup.encode(submission()))

    def command(self, *args, error=False):
        result = subprocess.run(
            [sys.executable, "-B", cup.__file__, "--roster", self.roster, *args],
            capture_output=True, timeout=15, encoding="utf-8")
        self.assertEqual(result.returncode, 2 if error else 0, result.stderr)
        return result.stderr if error else result.stdout

    def test_round_matches_original_kit_and_empty_roster_is_supported(self):
        site = self.root / "site"
        self.command("build", site)
        data = json.loads((site / "round-150.json").read_bytes())
        self.assertEqual(data, {"round": 150, "tasks": score.inputs(150)})
        # Keep these particular cases stable even if future contests change the generator.
        canonical = json.dumps(data["tasks"], sort_keys=True, separators=(",", ":")).encode()
        self.assertEqual(hashlib.sha256(canonical).hexdigest(),
                         "5dc4902596d1bc39affd9cca17c1f382f1ed099d40da9ec4f7117436a40eb13f")
        self.assertEqual(set(data["tasks"]), {"ascent", "uptime", "battery"})
        self.assertTrue(all(len(rows) == 4 for rows in data["tasks"].values()))
        self.assertEqual(json.loads((site / "relay-cup.json").read_bytes()), {"round": 150, "leaders": []})
        (site / "round-150.json").unlink()
        self.assertIn("already exists", self.command("build", site, error=True))
        self.assertFalse((site / "round-150.json").exists())

    def test_preview_and_local_add_recompute_scores_and_tied_ranks(self):
        original = self.roster.read_bytes()
        args = [self.entry, "--team", "North-7", "--issue", "21"]
        preview = json.loads(self.command("preview", *args))
        self.assertEqual(self.roster.read_bytes(), original)
        self.assertEqual(preview, {"team": "North-7", "issue": 21, "rank": 1,
                                  "ascent": 4, "uptime": 4, "battery": 4, "total": 12})
        self.assertEqual(json.loads(self.command("add", *args)), preview)
        cup.review(self.entry, "South_8", 5, roster=self.roster, add=True)
        partial = submission()
        partial["answers"]["ascent"][0] = None
        partial["answers"]["uptime"][0] = "0/0"
        self.entry.write_bytes(cup.encode(partial))
        cup.review(self.entry, "West", 7, roster=self.roster, add=True)
        data = json.loads(self.command("check"))
        self.assertEqual([x["issue"] for x in data["leaders"]], [5, 21, 7])
        self.assertEqual([x["rank"] for x in data["leaders"]], [1, 1, 3])
        self.assertEqual(data["leaders"][2], {"team": "West", "issue": 7, "rank": 3,
                                              "ascent": 3, "uptime": 3, "battery": 4, "total": 10})
        site = self.root / "site"
        cup.build_cup(site, self.roster)
        self.assertEqual(data, json.loads((site / "relay-cup.json").read_bytes()))
        self.assertNotIn("answers", json.dumps(data))

    def test_duplicate_aliases_issue_links_and_untrusted_fields_rejected(self):
        cup.review(self.entry, "North", 25, roster=self.roster, add=True)
        original = self.roster.read_bytes()
        for team, issue in (("nORTH", 30), ("South", 25), ("x", 1), ("x" * 25, 1),
                            ("<script>", 1), ("=SUM", 1), ("-team", 1), ("team/../other", 1),
                            ("a b", 1), ("South", True), ("South", 0), ("South", 10 ** 9),
                            ("South", "https://example.invalid/")):
            with self.subTest(team=team, issue=issue), self.assertRaises(ValueError):
                cup.review(self.entry, team, issue, roster=self.roster, add=True)
            self.assertEqual(self.roster.read_bytes(), original)

    def test_invalid_answer_files_never_replace_the_roster(self):
        good = submission()
        encoded = json.dumps(good)
        malformed = [
            encoded.replace('"round": 150', '"round": 150, "round": 150'),
            encoded.replace("150", "151", 1), encoded.replace("150", "150.0", 1),
            encoded.replace('"ascent":', '"ascent": [], "ascent":'),
            json.dumps(dict(good, name="personal information")),
            json.dumps(dict(good, total=12)),
            json.dumps({"round": 150, "answers": {"ascent": []}}),
            " " * 4097, "[]", "{" * 10000,
        ]
        for value in (True, 123, "12", "2/-5", "2/5\n", "=SUM", "100000000/0"):
            bad = submission()
            bad["answers"]["battery"][1] = value
            malformed.append(json.dumps(bad))
        original = self.roster.read_bytes()
        for index, content in enumerate(malformed):
            self.entry.write_text(content, encoding="utf-8")
            with self.subTest(index=index), self.assertRaises(ValueError):
                cup.review(self.entry, "North", 3, roster=self.roster, add=True)
            self.assertEqual(self.roster.read_bytes(), original)
        self.assertIn("ordinary file", self.command("add", self.root, "--team", "South", "--issue", "25", error=True))

    def test_hand_edited_roster_cannot_supply_scores_or_bad_answers(self):
        row = dict(team="North", issue=7, answers=submission()["answers"])
        site = self.root / "site"
        for records in ([dict(row, rank=1)], [dict(row, total=12)], [dict(row, answers=None)],
                        [row, row], [None] * 1000, "entries"):
            self.roster.write_bytes(cup.encode({"round": 150, "entries": records}))
            with self.assertRaises(ValueError):
                cup.build_cup(site, self.roster)
            self.assertFalse(site.exists())

    def test_checked_in_roster_is_validated_without_requiring_any_entries(self):
        board = cup.leaderboard()
        self.assertEqual(board["round"], 150)
        for row in board["leaders"]:
            self.assertEqual(row["total"], sum(row[key] for key in ("ascent", "uptime", "battery")))
            self.assertLessEqual(row["total"], 12)


if __name__ == "__main__":
    unittest.main()
