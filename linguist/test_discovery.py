"""Offline checks for the bounded public repository fallback."""

import json
import unittest
from unittest.mock import patch
from urllib.parse import parse_qs, urlsplit

import discovery


def repo(number, full_name="zannx/ArcticC", **changes):
    login, name = full_name.split("/")
    data = dict(id=number, owner=dict(login=login, id=100 + number), name=name, full_name=full_name,
                private=False, fork=False, visibility="public", disabled=False, default_branch="main")
    return {**data, **changes}


def page(*items, total=None, incomplete=False):
    return dict(total_count=len(items) if total is None else total, incomplete_results=incomplete, items=list(items))


def blob(path="main.arcticc", sha="a" * 40, mode="100644", kind="blob"):
    return dict(type=kind, path=path, mode=mode, sha=sha)


def tree(*entries, truncated=False):
    return dict(sha="b" * 40, tree=list(entries), truncated=truncated)


class DiscoveryTests(unittest.TestCase):
    def test_scoped_queries_best_match_order_and_shared_blobs(self):
        requests = []
        public = repo(1, default_branch="feature/default")
        example = repo(2, "User/one")
        other = repo(3, "User/two")
        paths = {
            "/repos/zannx/arcticc/git/trees/feature%2Fdefault?recursive=1":
                tree(blob("src/app.arcticc"), blob("src/other.arcticc", mode="100755"),
                     blob("link.arcticc", mode="120000"), blob("submodule.arcticc", mode="160000", kind="commit"),
                     blob("README.md"), blob("example.arcticc.png")),
            "/repos/user/one/git/trees/main?recursive=1": tree(blob()),
            "/repos/user/two/git/trees/main?recursive=1": tree(blob("src/vaja.arcticc", "c" * 40)),
        }

        def fetch(path):
            if path.startswith("/search/repositories?"):
                params = parse_qs(urlsplit(path).query)
                query = discovery.QUERY + (" -user:zannx" if requests else "")
                self.assertEqual(params, {"q": [query], "per_page": ["50"]})
                return page(public, example, other)  # Simulate the server ignoring -user.
            requests.append(path)
            return paths[path]

        cache = {}
        all_owners = discovery.sample(fetch=fetch, cache=cache)
        outside = discovery.sample(outside=True, fetch=fetch, cache=cache)
        self.assertEqual(requests, list(paths))
        self.assertEqual(all_owners["status"], "partial")
        self.assertEqual(all_owners["method"], "repository discovery")
        self.assertEqual(all_owners["counts"], dict(
            files=4, repositories=3, owners=2, distinct_file_contents=2,
            files_by_owner={"zannx": 2, "user": 2},
            files_by_repository={"zannx/arcticc": 2, "user/one": 1, "user/two": 1}))
        self.assertEqual(outside["counts"]["files_by_owner"], {"user": 2})
        self.assertEqual(outside["inspected_trees"], 2)
        self.assertNotIn("src/vaja.arcticc", str((outside, cache)))
        self.assertNotIn("zannx/arcticc", str(outside))

    def test_reject_unsafe_unverified_and_duplicate_candidates_before_fetch(self):
        bad = [None, {}, repo(2, private=True), repo(3, fork=True), repo(4, visibility="internal"),
               repo(5, disabled=True), repo(6, "user/.."), repo(7, "user/other?query"),
               repo(8, "bad user/name"), repo(9, default_branch="../user"),
               repo(10, default_branch="/main"), repo(11, name="another"), repo(True),
               repo(13, owner=dict(login="zannx", id=-1)), repo(14, "Zannx/ARCTICC"), repo(1, "user/other")]
        seen = []

        def fetch(path):
            if path.startswith("/search/"):
                return page(repo(1), *bad)
            seen.append(path)
            return tree(blob())

        result = discovery.sample(fetch=fetch)
        self.assertEqual(seen, ["/repos/zannx/arcticc/git/trees/main?recursive=1"])
        self.assertEqual(result["counts"]["files"], 1)
        self.assertNotIn("another", str(result))

    def test_no_inflation_from_incomplete_invalid_or_unavailable_trees(self):
        invalid = [tree(blob(), truncated=True), tree(blob(sha="not-an-id")), tree(blob(), blob()),
                   tree(blob("../main.arcticc")), tree(blob("a//b.arcticc")), tree(blob("a\\b.arcticc")),
                   tree(blob("\ncommand.arcticc")), tree(None), dict(truncated=False, tree=[blob()])]
        for bad in invalid:
            with self.subTest(bad=bad):
                responses = iter([page(repo(1), repo(2, "other/broken")), tree(blob()), bad])
                row = discovery.sample(fetch=lambda _: next(responses))
                self.assertEqual(row["counts"]["files_by_repository"], {"zannx/arcticc": 1})
                self.assertTrue(any("skipped" in warning for warning in row["warnings"]))
                self.assertNotIn("broken", str(row))

    def test_never_return_zero_for_a_total_failure(self):
        for result in (None, {}, page(total=-1), page(total=True), page(total=2), page(incomplete=True),
                       page(repo(1, private=True)), page(repo(1))):
            with self.subTest(result=result), self.assertRaises(ValueError):
                discovery.sample(fetch=lambda _: result)
        with self.assertRaises(ValueError) as error:
            discovery.sample(fetch=lambda _: self.unavailable())
        self.assertNotIn("private response", str(error.exception))

    @staticmethod
    def unavailable():
        raise OSError("private response")

    def test_non_matches_are_partial_even_with_complete_search(self):
        for results in ([page()], [page(repo(1)), tree(blob("other.txt"))]):
            responses = iter(results)
            row = discovery.sample(fetch=lambda _: next(responses))
            self.assertEqual(row["status"], "partial")
            self.assertEqual(row["counts"]["files"], 0)
            self.assertTrue(row["warnings"])

    def test_hard_cap_and_timeout(self):
        candidates = page(*(repo(i, f"owner/r{i}") for i in range(1, 53)))
        seen = []

        def fetch(path):
            if path.startswith("/search/"):
                return candidates
            seen.append(path)
            return tree(blob())

        row = discovery.sample(fetch=fetch)
        self.assertEqual(len(seen), 50)
        self.assertEqual(row["counts"]["files"], 50)
        self.assertEqual(row["counts"]["distinct_file_contents"], 1)
        with patch("discovery.time.monotonic", side_effect=[0, 1, 1000]):
            row = discovery.sample(fetch=fetch)
        self.assertEqual(row["inspected_trees"], 1)
        self.assertIn("discovery time budget reached", row["warnings"])

    def test_rate_limit_and_read_errors_keep_only_the_observations(self):
        responses = iter([page(repo(1), repo(2, "other/missing"), repo(3, "other/limited"), repo(4, "other/last")),
                          tree(blob()), OSError("private response"), discovery.RateLimited("private response")])

        def fetch(path):
            result = next(responses)
            if isinstance(result, Exception):
                raise result
            return result

        row = discovery.sample(fetch=fetch)
        self.assertEqual(row["inspected_trees"], 1)
        self.assertNotIn("private response", str(row))
        self.assertIn("GitHub access or rate limit reached", row["warnings"])

    @patch("discovery.HTTPSConnection")
    def test_transport_is_read_only_bounded_and_refuses_redirects(self, connection):
        client = connection.return_value
        response = client.getresponse.return_value
        response.status = 200
        response.read.return_value = json.dumps(page()).encode()
        with patch.dict("os.environ", {"GH_TOKEN": "fixture"}):
            discovery.sample()
        connection.assert_called_once_with("api.github.com", timeout=8)
        self.assertEqual(client.request.call_args.args[0], "GET")
        response.read.assert_called_once_with(discovery.MAX_RESPONSE + 1)
        for status in (301, 403, 429, 503):
            response.status = status
            with self.assertRaises(ValueError):
                discovery.sample()
        self.assertEqual(client.request.call_count, 5)
        self.assertEqual(client.close.call_count, 5)


if __name__ == "__main__":
    unittest.main()
