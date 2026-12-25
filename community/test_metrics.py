# SPDX-License-Identifier: MIT
import tempfile
import unittest
from pathlib import Path

import metrics


def fixture(key):
    if "/commits?" in key:
        result = [dict(author=None), dict(author=dict(type="Bot", login="build", id=3)),
                  dict(author=dict(type="User", login="Zannx", id=4)),
                  dict(author=dict(type="User", login="Lea", id=5))]
        if key.startswith("org/"):
            result.append(dict(author=dict(type="User", login="Ben", id=6)))
        return result
    if "/commits/" in key:
        return dict(sha="a" * 40, commit=dict(tree=dict(sha="b" * 40)))
    if "/git/trees/" in key:
        return dict(truncated=False, tree=[
            dict(type="blob", mode="100644", path="main.arcticc", sha="c" * 40),
            dict(type="blob", mode="120000", path="link.arcticc"),
            dict(type="tree", mode="040000", path="folder.arcticc"),
            dict(type="blob", mode="100644", path="README")])
    return dict(full_name=key, private=False, disabled=False, fork=False, visibility="public",
                default_branch="main", owner=dict(type="Organization" if key.startswith("org/") else "User"))


class CensusTests(unittest.TestCase):
    def test_inventory_counts_shared_blobs_once(self):
        snapshot, unique = metrics.inventory([], fixture)
        self.assertEqual(snapshot["totals"]["files"], 2)
        self.assertEqual(unique, 1)

        def missing_hash(key):
            data = fixture(key)
            if "/git/trees/" in key:
                del data["tree"][0]["sha"]
            return data

        with self.assertRaisesRegex(ValueError, "content ID"):
            metrics.inventory([], missing_hash)

    def test_owner_count(self):
        projects = [dict(kind="community", repository="https://github.com/" + name, revision="a" * 40,
                         source="https://github.com/" + name + "/blob/" + "a" * 40 + "/main.arcticc")
                    for name in ("Lea/a", "lea/A", "lea/b", "org/x")]
        data = metrics.collect(projects, fixture)
        self.assertEqual(data["totals"], dict(files=5, repositories=5, community_repositories=3,
                                              independent_owners=1, independent_authors=2))
        data["totals"]["files"] = 9
        with self.assertRaises(ValueError):
            metrics.validate(data)

    def test_paged_authors(self):
        def api(key):
            self.assertIn("path=src%2Fmax+value.arcticc", key)
            if key.endswith("page=1"):
                return [dict(author=dict(type="User", login="Lee", id=8))] * 100
            self.assertTrue(key.endswith("page=2"))
            return [dict(author=dict(type="User", login="Kai", id=7))]

        self.assertEqual(metrics.contributors(api, "team/app", "a" * 40, "src/max value.arcticc"), {7, 8})
        with self.assertRaises(ValueError):
            metrics.contributors(lambda key: [], "team/app", "a" * 40, "main.arcticc")

    def test_no_partial_refresh(self):
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "previous.json"
            path.write_bytes(b"prior")
            for bad in (dict(fork=True), dict(private=True), dict(fork=None), dict(truncated=True),
                        dict(truncated=None), dict(tree=[])):
                with self.assertRaises(ValueError):
                    metrics.refresh(path, lambda key: fixture(key) | bad if "/commits/" not in key else fixture(key))
                self.assertEqual(path.read_bytes(), b"prior")

    def test_checked_snapshot(self):
        metrics.read_snapshot()
