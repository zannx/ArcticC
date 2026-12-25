"""Exercise scheduled observation with simulated GitHub responses only."""

import contextlib
import copy
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import adoption
import monitor


def page(*names, total=None, partial=False):
    items = [dict(repository=dict(full_name=name, private=False, fork=False),
                  path="main.arcticc", sha="d" * 40) for name in names]
    return dict(total_count=len(items) if total is None else total, incomplete_results=partial, items=items)


def inventory(projects):
    return monitor.metrics.read_snapshot(), 1


class MonitorTests(unittest.TestCase):
    def setUp(self):
        self.baseline = monitor.metrics.read_snapshot()

    def test_outside_search_is_separate_and_redacts_private_results(self):
        queries = []

        def search(number, query):
            queries.append((number, query))
            if query == adoption.QUERY:
                return page("zannx/ArcticC", "other/one", "other/two")
            result = page("other/one", "third/three", "private/secret", "fork/clone")
            result["items"][2]["repository"]["private"] = True
            result["items"][3]["repository"]["fork"] = True
            return result

        report, _ = monitor.collect(self.baseline, search, inventory)
        self.assertEqual(queries, [(1, adoption.QUERY), (1, adoption.QUERY + " -user:zannx")])
        counts = report["searches"]["outside"]["counts"]
        self.assertEqual(counts["files_by_owner"], {"other": 1, "third": 1})
        self.assertEqual(counts["distinct_file_contents"], 1)
        self.assertEqual(report["unreviewed_candidates"], ["other/one", "third/three"])
        self.assertIn("Found 2 unlisted", monitor.markdown(report))
        for hidden in ["private/secret", "fork/clone", "main.arcticc"]:
            self.assertNotIn(hidden, str(report))
        self.assertNotIn("other/one", monitor.markdown(report))

    def test_detects_moving_pages_caps_and_filter_mismatch(self):
        for second in (page("one/a", total=2), page("two/b", total=1)):
            data = adoption.summarize([page("one/a", total=2), second], [])
            self.assertTrue(data["rest_incomplete"])
        capped = monitor.sample(adoption.QUERY, lambda n, q: page(f"owner/p{n}", total=1300))
        self.assertIn("REST result limit exceeded", capped["warnings"])
        outside = monitor.sample(monitor.OUTSIDE, lambda n, q: page("Zannx/a"))
        self.assertEqual(outside["status"], "partial")
        self.assertEqual(outside["counts"]["files"], 0)

    def test_existing_showcase_projects_are_not_new_candidates(self):
        snapshot = copy.deepcopy(self.baseline)
        snapshot["repositories"].append(dict(name="Other/One", owner_type="User", commit="a" * 40,
                                             paths=["main.arcticc"], reviewed_sources=["main.arcticc"],
                                             additional_authors=1))
        snapshot["totals"] = monitor.metrics.totals(snapshot["repositories"])
        report, _ = monitor.collect(self.baseline, lambda n, q: page("other/one", "other/two"),
                                    lambda projects: (snapshot, 2))
        self.assertEqual(report["unreviewed_candidates"], ["other/two"])
        self.assertEqual(report["reviewed"]["changes"]["community_repositories"], 1)

    def test_failed_or_partial_search_does_not_claim_no_external_users(self):
        def search(number, query):
            if query == adoption.QUERY:
                raise OSError("private fault text")
            return page(partial=True)

        report, snapshot = monitor.collect(self.baseline, search, inventory)
        self.assertIsNotNone(snapshot)
        self.assertNotIn("private fault text", str(report))
        self.assertNotIn("counts", report["searches"]["all"])
        summary = monitor.markdown(report)
        self.assertIn("| All owners | — | — | — | — | unavailable |", summary)
        self.assertIn("| Excluding zannx | — | — | — | — | partial", summary)

    def test_usable_search_is_saved_if_reviewed_projects_are_unavailable(self):
        with tempfile.TemporaryDirectory() as root:
            out = Path(root) / "run"
            with patch("sys.argv", ["monitor.py", "--output", str(out)]), \
                    patch("monitor.metrics.inventory", side_effect=ValueError("not a public tree")), \
                    patch("adoption.fetch_page", return_value=page()), \
                    contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()), \
                    self.assertRaises(SystemExit) as result:
                monitor.main()
            self.assertEqual(result.exception.code, 1)
            self.assertFalse((out / "ecosystem.json").exists())
            data = json.loads((out / "usage.json").read_bytes())
            self.assertEqual(data["reviewed"], {"status": "unavailable"})
            self.assertIsNone(data["unreviewed_candidates"])
            self.assertIn("| Excluding zannx | 0 | 0 | 0 | 0 | observed |", (out / "summary.md").read_text("utf-8"))

    def test_new_snapshot_can_be_used_as_next_baseline(self):
        current = copy.deepcopy(self.baseline)
        row = current["repositories"][0]
        row["paths"] = sorted(row["paths"] + ["new-observation.arcticc"])
        current["totals"]["files"] += 1
        with tempfile.TemporaryDirectory() as root:
            out = Path(root) / "run"
            with patch("sys.argv", ["monitor.py", "--output", str(out)]), \
                    patch("monitor.metrics.inventory", return_value=(current, 2)), \
                    patch("adoption.fetch_page", return_value=page()), contextlib.redirect_stdout(io.StringIO()):
                monitor.main()
                with self.assertRaises(FileExistsError):
                    monitor.main()
            saved = monitor.metrics.read_snapshot(out / "ecosystem.json")
            data = json.loads((out / "usage.json").read_bytes())
            self.assertEqual(data["reviewed"]["changes"]["files"], 1)
            self.assertEqual(data["reviewed"]["distinct_file_contents"], 2)
            self.assertEqual(monitor.compare(saved, current, 2)["changes"]["files"], 0)
            saved["checked_at"] = "9999-12-01T00:00:00+00:00"
            with self.assertRaisesRegex(ValueError, "newer"):
                monitor.compare(saved, current, 2)

    def test_denied_code_search_has_a_separate_repository_sample(self):
        def denied(number, query):
            raise adoption.SearchHttpError(403)

        def discover(*, outside, cache):
            cache["counter"] = cache.get("counter", 0) + 1
            self.assertEqual(cache["counter"], 2 if outside else 1)
            return dict(status="partial", counts={"files_by_repository": {"other/one": 1}, "files": 1})

        report, _ = monitor.collect(self.baseline, denied, inventory, discover)
        summary = monitor.markdown(report)
        self.assertIn("unavailable (HTTP 403)", summary)
        self.assertIn("Repository discovery (partial coverage)", summary)
        self.assertNotIn("counts", report["searches"]["outside"])
        self.assertEqual(report["unreviewed_candidates"], ["other/one"])
        self.assertNotIn("other/one", summary)
        strict, _ = monitor.collect(self.baseline, denied, inventory)
        self.assertIsNone(strict["unreviewed_candidates"])

    def test_only_a_working_fallback_can_supply_a_partial_report(self):
        for failure in (False, True):
            with self.subTest(failure=failure), tempfile.TemporaryDirectory() as root:
                out = Path(root) / "run"
                sample = dict(status="partial", counts={"files_by_repository": {}})
                output = io.StringIO()
                with patch("sys.argv", ["monitor.py", "--output", str(out), "--repository-fallback"]), \
                        patch("monitor.metrics.inventory", side_effect=inventory), \
                        patch("adoption.fetch_page", side_effect=adoption.SearchHttpError(403)), \
                        patch("monitor.discovery.sample", return_value=sample,
                              side_effect=OSError("private fault text") if failure else None), \
                        contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
                    if failure:
                        with self.assertRaises(SystemExit) as result:
                            monitor.main()
                        self.assertEqual(result.exception.code, 1)
                    else:
                        monitor.main()
                        self.assertIn("::warning::", output.getvalue())
                data = (out / "usage.json").read_text(encoding="utf-8")
                self.assertNotIn("private fault text", data + output.getvalue())
                self.assertEqual(json.loads(data)["unreviewed_candidates"], None if failure else [])

    def test_shared_rate_limit_for_both_queries(self):
        with patch("adoption.fetch_page", return_value=page()), patch("monitor.time.sleep") as wait:
            fetch = monitor.live_pages()
            for n in range(1, 11):
                fetch(n, adoption.QUERY)
            wait.assert_not_called()
            fetch(1, monitor.OUTSIDE)
            wait.assert_called_once_with(61)

    def test_unusable_results_rejected(self):
        for bad in ([], [page(total=-1)], [page(total=True)], [dict(items=[None], total_count=1)]):
            with self.assertRaises(ValueError):
                adoption.summarize(bad, [])


if __name__ == "__main__":
    unittest.main()
