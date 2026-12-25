"""Compare public ArcticC project trees with a reviewed baseline and sample GitHub code search."""

import argparse
from datetime import datetime, timezone
from http.client import HTTPException
import json
from pathlib import Path
import sys
import time

import adoption

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "community"))
import metrics
from showcase import load_projects


OUTSIDE = adoption.QUERY + " -user:zannx"
FAILURES = (KeyError, TypeError, ValueError, OSError, HTTPException)


def live_pages():
    """Share the ten requests per minute allowance across the two searches."""
    requests = 0

    def fetch(page, query):
        nonlocal requests
        if requests == 10:
            time.sleep(61)
            requests = 0
        requests += 1
        return adoption.fetch_page(page, query)

    return fetch


def sample(query, fetch):
    """Report one query independently, including when the overall search reaches its cap."""
    pages = adoption.search(lambda page: fetch(page, query))
    results = adoption.summarize(pages, ["zannx"], query)
    outside = query == OUTSIDE
    counts = results["remaining_sample" if outside else "public_nonfork_sample"]
    warnings = []
    if results["rest_incomplete"]:
        warnings.append("incomplete or changing results")
    if results["rest_result_cap_exceeded"]:
        warnings.append("REST result limit exceeded")
    if outside and results["public_nonfork_sample"]["files"] != counts["files"]:
        warnings.append("excluded owner appeared in results")
    return dict(query=query, status="partial" if warnings else "observed", warnings=warnings, counts=counts)


def compare(baseline, snapshot, distinct):
    before = metrics.validate(baseline)
    after = metrics.validate(snapshot)
    if datetime.fromisoformat(before["checked_at"]) > datetime.fromisoformat(after["checked_at"]):
        raise ValueError("Baseline is newer than the live inventory.")
    totals = after["totals"]
    if not 0 < distinct <= totals["files"]:
        raise ValueError("Invalid content count.")
    return dict(status="observed", checked_at=after["checked_at"], totals=totals,
                distinct_file_contents=distinct, baseline_checked_at=before["checked_at"],
                changes={key: count - before["totals"][key] for key, count in totals.items()})


def collect(baseline, fetch, inventory):
    """Keep the other sources useful if an endpoint cannot be reached."""
    snapshot = None
    try:
        current, distinct = inventory(load_projects())
        reviewed = compare(baseline, current, distinct)
        snapshot = current
    except FAILURES:
        reviewed = dict(status="unavailable")
    searches = {}
    for key, query in (("all", adoption.QUERY), ("outside", OUTSIDE)):
        try:
            searches[key] = sample(query, fetch)
        except FAILURES:
            # Never include raw API responses, exceptions or authentication details.
            searches[key] = dict(query=query, status="unavailable")
    # Discovery does not imply review or ownership. Keep names in the JSON only.
    candidates = None
    if snapshot and searches["outside"]["status"] != "unavailable":
        listed = {row["name"].casefold() for row in snapshot["repositories"]}
        matches = searches["outside"]["counts"]["files_by_repository"]
        candidates = sorted(set(matches) - listed)
    report = dict(schema=1, observed_utc=datetime.now(timezone.utc).isoformat(timespec="seconds"),
                  reviewed=reviewed, searches=searches, unreviewed_candidates=candidates,
                  limitations="The inventory and searches overlap. Never add their counts. "
                              "Neither proves last-year indexing, independent usage or Linguist eligibility.")
    return report, snapshot


def markdown(report):
    """Only fixed labels, numeric results and validated dates enter the Actions summary."""
    lines = ["# ArcticC usage review", "", report["observed_utc"], "", "## Reviewed public projects", ""]
    row = report["reviewed"]
    if row["status"] == "unavailable":
        lines.append("Tree comparison unavailable. Check access, reviewed source paths and snapshot dates.")
    else:
        date = datetime.fromisoformat(row["baseline_checked_at"]).isoformat()
        lines.extend([f"Changes since the reviewed snapshot at {date}.", "",
                      "| Metric | Current | Change |", "| --- | ---: | ---: |"])
        for key, label in (("files", "Regular .arcticc files"), ("repositories", "Repositories"),
                           ("community_repositories", "Outside repositories"),
                           ("independent_owners", "Outside personal owners"),
                           ("independent_authors", "Outside linked authors")):
            lines.append(f"| {label} | {row['totals'][key]} | {row['changes'][key]:+d} |")
        lines.extend(["", f"Distinct Git blobs across all reviewed projects: {row['distinct_file_contents']}."])
    lines.extend(["", "## Public non-fork code search samples", "",
                  "| REST query | Files | Distinct blobs | Repositories | Owners | Status |",
                  "| --- | ---: | ---: | ---: | ---: | --- |"])
    for key, label in (("all", "All owners"), ("outside", "Excluding zannx")):
        result = report["searches"][key]
        counts = result.get("counts", {})
        status = result["status"]
        if status == "partial":
            status += " (" + ", ".join(result["warnings"]) + ")"
        cells = [str(counts.get(k, "—")) if counts.get(k) or status == "observed" else "—"
                 for k in ("files", "distinct_file_contents", "repositories", "owners")]
        lines.append("| " + " | ".join([label, *cells, status]) + " |")
    if report["unreviewed_candidates"]:
        count = len(report["unreviewed_candidates"])
        lines.extend(["", f"Found {count} unlisted outside repositories. Check unreviewed_candidates "
                      "in usage.json for copies, authorship and licenses before listing any project."])
    lines.extend(["", "Partial rows show only observed matches. A dash means unknown. "
                  "For unavailable searches check authentication and API rate limits.", "",
                  report["limitations"], "",
                  f"[Review on GitHub]({adoption.WEB}) · "
                  f"[Exclude zannx]({adoption.WEB}+NOT+user%3Azannx) · "
                  "[Linguist criteria](https://github.com/github-linguist/linguist/blob/main/"
                  "CONTRIBUTING.md#language-extension-and-filename-usage-requirements)", ""])
    return "\n".join(lines)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--baseline", type=Path, default=metrics.SNAPSHOT, help="previous reviewed ecosystem.json")
    parser.add_argument("--output", type=Path, required=True, help="new directory for this observation")
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=False)
    report, snapshot = collect(metrics.read_snapshot(args.baseline), live_pages(), metrics.inventory)
    for name, value in (("usage.json", report), ("ecosystem.json", snapshot)):
        if value is not None:
            (args.output / name).write_text(json.dumps(value, indent=2) + "\n", encoding="utf-8")
    (args.output / "summary.md").write_text(markdown(report), encoding="utf-8")
    states = [report["reviewed"]["status"]] + [row["status"] for row in report["searches"].values()]
    print("Reviewed projects, all owners, outside owners:", ", ".join(states))
    if "unavailable" in states:
        parser.exit(1, "One or more sources unavailable. See summary.md for details.\n")
    if "partial" in states:
        print("::warning::GitHub returned a partial search sample. Check the report before drawing conclusions.")


if __name__ == "__main__":
    main()
