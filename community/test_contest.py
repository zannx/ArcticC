# SPDX-License-Identifier: MIT
"""Offline round, scoring, and classroom packaging checks."""

import json
from pathlib import Path
import tempfile
import unittest
from zipfile import ZipFile

import challenges
from contest import score


def entry():
    return {"round": 42, "answers": {
        "ascent": ["50/133", "241/245", "262/353", "1093/970"],
        "uptime": ["4/1", "6/3", "1/2", "13/4"],
        "battery": ["12/12", "0/23", "21/21", "30/34"],
    }}


class CompetitionTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)

    def test_scoring_agrees_with_academy(self):
        for task in challenges.load_tasks():
            for case in task["cases"]:
                actual = score.expected(task["id"], json.loads(case["input"]))
                self.assertEqual(actual, case["output"])

    def test_round_reproduces_reference_answers(self):
        first = score.inputs(42)
        self.assertNotEqual(first, score.inputs(43))
        self.assertEqual(first, score.inputs(42))
        self.assertEqual({name: [score.expected(name, values) for values in cases]
                          for name, cases in first.items()}, entry()["answers"])

    def test_ties_partial_credit_and_nulls(self):
        text = json.dumps(entry())
        for team in (12, 4):
            (self.root / f"team-{team}.json").write_text(text)
        partial = entry()
        partial["answers"]["ascent"][0] = "0/0"
        partial["answers"]["battery"] = [None] * 4
        (self.root / "team-2.json").write_text(json.dumps(partial))
        self.assertEqual(score.standings(self.root, 42),
                         [(1, 4, 4, 4, 4, 12), (1, 12, 4, 4, 4, 12), (3, 2, 3, 4, 0, 7)])

    def test_stop_on_invalid_folder_or_entry(self):
        for name in (None, "team-0.json", "team-01.json", "main.arcticc", "name.json"):
            if name:
                (self.root / name).write_text(json.dumps(entry()))
            with self.subTest(name=name), self.assertRaises(ValueError):
                score.standings(self.root, 42)
            if name:
                (self.root / name).unlink()

    def test_wrong_round_duplicate_keys_personal_data_and_injected_values_rejected(self):
        good = json.dumps(entry())
        for text in ("", " " * 4097, good.replace("42", "41"), good.replace("42", '42, "round":42'),
                     good.replace("42", '42, "name":"Name"'), good.replace('"4/1", ', ''),
                     good.replace("4/1", "=2+2"), good.replace('"4/1"', 'true')):
            (self.root / "team-1.json").write_text(text)
            with self.subTest(text=text[:40]), self.assertRaises(ValueError):
                score.standings(self.root, 42)

    def test_archives_keep_roles_and_language_separate(self):
        for lang in challenges.LANGUAGES:
            for role in ("teacher", "worksheet"):
                (self.root / f"{role}-{lang}.html").write_text(f"<h1>{role} {lang}</h1>")
        (self.root / "program-sl.html").write_text("<h1>Rastlinjak</h1>")
        challenges.build_challenges(self.root)
        with (ZipFile(self.root / "contest-kit.zip") as contest,
              ZipFile(self.root / "school-kit.zip") as school):
            self.assertEqual(school.read("program-sl.html"), b"<h1>Rastlinjak</h1>")
            self.assertFalse(any(".github/" in path or "solutions/" in path for path in contest.namelist()))
            for lang in challenges.LANGUAGES:
                self.assertIn(f"teams/{lang}/play.py", contest.namelist())
                for task in challenges.load_tasks():
                    path = f"teams/{lang}/{task['id']}/main.arcticc"
                    self.assertEqual(contest.read(path).decode().strip(), task[lang]["starter"])
                with ZipFile(self.root / f"challenge-relay-{lang}.zip") as starter:
                    self.assertEqual(starter.read("main.arcticc"), school.read(f"students/relay-{lang}/main.arcticc"))
                    self.assertNotEqual(starter.read("main.arcticc"), school.read(f"solutions/relay-{lang}/main.arcticc"))
                    self.assertEqual(starter.read("cases.json"), school.read(f"solutions/relay-{lang}/cases.json"))
