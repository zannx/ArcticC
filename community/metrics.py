# SPDX-License-Identifier: MIT
"""Refresh the reviewed public ArcticC census explicitly, or check a saved snapshot offline."""

import argparse
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import re
import tempfile
from urllib.parse import quote, unquote, urlencode
from urllib.request import build_opener, HTTPRedirectHandler, Request

from showcase import load_projects, REPOSITORY

SNAPSHOT = Path(__file__).with_name("ecosystem.json")
CORE = ("zannx/ArcticC", "zannx/ArcticC-OS")


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


def github(path):
    headers = {"Accept": "application/vnd.github+json", "User-Agent": "ArcticC-ecosystem"}
    if token := os.getenv("GH_TOKEN"):
        headers["Authorization"] = "Bearer " + token
    req = Request("https://api.github.com/repos/" + path, headers=headers)
    with build_opener(NoRedirect).open(req, timeout=30) as response:
        return json.load(response)


def targets(projects):
    selected = {name.lower(): set() for name in CORE}
    for project in projects:
        if project["kind"] == "community":
            repository = project["repository"].removeprefix("https://github.com/").lower()
            source = unquote(project["source"].split("/blob/" + project["revision"] + "/", 1)[1])
            selected.setdefault(repository, set()).add(source)
    return selected


def contributors(api, repository, commit, path):
    """Count linked author accounts once, without retaining personal metadata."""
    ids = set()
    page = 1
    while True:
        params = urlencode(dict(sha=commit, path=path, per_page=100, page=page))
        commits = api(repository + "/commits?" + params)
        if not isinstance(commits, list) or (page == 1 and not commits):
            raise ValueError(f"Missing history for {repository}/{path}")
        for item in commits:
            author = item["author"]
            if author and author["type"] == "User" and author["login"].lower() != "zannx":
                ids.add(author["id"])
        if len(commits) < 100:
            return ids
        page += 1


def totals(rows):
    outsiders = [r for r in rows if r["name"].split("/")[0].lower() != "zannx"]
    return dict(repositories=len(rows), files=sum(len(r["paths"]) for r in rows),
                community_repositories=len(outsiders),
                independent_authors=sum(r["additional_authors"] for r in outsiders),
                independent_owners=len({r["name"].split("/")[0].lower() for r in outsiders
                                        if r["owner_type"] == "User"}))


def validate(data):
    if data["schema"] != 1 or not datetime.fromisoformat(data["checked_at"]).tzinfo:
        raise ValueError("Invalid snapshot metadata")
    seen = set()
    rows = data["repositories"]
    for row in rows:
        name, paths = row["name"], row["paths"]
        match = REPOSITORY.fullmatch("https://github.com/" + name)
        if not match or match[2] in (".", "..") or name.lower() in seen:
            raise ValueError("Invalid or duplicate repository")
        seen.add(name.lower())
        if row["owner_type"] not in ("User", "Organization") or not re.fullmatch("[0-9a-f]{40}", row["commit"]):
            raise ValueError("Missing owner or revision")
        if not paths or paths != sorted(set(paths)) or any(not p.endswith(".arcticc") for p in paths):
            raise ValueError("Invalid source paths")
        reviewed = row["reviewed_sources"]
        if (reviewed != sorted(set(reviewed)) or not set(reviewed).issubset(paths)
                or bool(reviewed) != (match[1].lower() != "zannx")):
            raise ValueError("Invalid reviewed source list")
        if (type(row["additional_authors"]) is not int or row["additional_authors"] < 0
                or (not reviewed and row["additional_authors"])):
            raise ValueError("Invalid author count")
    if any(name.lower() not in seen for name in CORE) or data["totals"] != totals(rows):
        raise ValueError("Incomplete or inconsistent totals")
    return data


def inventory(projects, api=github):
    """Return the reviewed snapshot and number of unique Git blobs across all trees."""
    rows, seen, contents = [], set(), set()
    for key, sources in targets(projects).items():
        repo = api(key)
        if (repo["private"] is not False or repo["fork"] is not False or repo["disabled"] is not False
                or repo["full_name"].lower() != key
                or repo["visibility"] != "public"):
            raise ValueError(f"{key} is not the expected public non-fork")
        head = api(key + "/commits/" + quote(repo["default_branch"], safe=""))
        tree = api(key + "/git/trees/" + head["commit"]["tree"]["sha"] + "?recursive=1")
        if tree["truncated"] is not False:
            raise ValueError(f"Incomplete tree for {key}")
        paths = []
        for entry in tree["tree"]:
            if (entry["type"] == "blob" and entry["mode"] in ("100644", "100755")
                    and entry["path"].endswith(".arcticc")):
                if not re.fullmatch("[0-9a-f]{40}", entry.get("sha", "")):
                    raise ValueError(f"Missing content ID in {key}")
                paths.append(entry["path"])
                contents.add(entry["sha"])
        paths.sort()
        if not sources.issubset(paths):
            raise ValueError(f"A reviewed source moved in {key}. Check the showcase before refreshing.")
        before = len(seen)
        for path in sorted(sources):
            seen.update(contributors(api, key, head["sha"], path))
        rows.append(dict(name=repo["full_name"], owner_type=repo["owner"]["type"],
                         commit=head["sha"], reviewed_sources=sorted(sources),
                         additional_authors=len(seen) - before, paths=paths))
    snapshot = dict(schema=1, checked_at=datetime.now(timezone.utc).isoformat(timespec="seconds"),
                    repositories=rows, totals=totals(rows))
    return validate(snapshot), len(contents)


def collect(projects, api=github):
    return inventory(projects, api)[0]


def read_snapshot(path=SNAPSHOT):
    return validate(json.loads(path.read_bytes()))


def refresh(path=SNAPSHOT, api=github):
    data = collect(load_projects(), api)
    with tempfile.TemporaryDirectory(dir=path.parent) as folder:
        updated = Path(folder) / "snapshot.json"
        updated.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
        updated.replace(path)
    return data


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--refresh", action="store_true", help="read GitHub and replace the saved snapshot")
    args = parser.parse_args()
    snapshot = refresh() if args.refresh else read_snapshot()
    print(snapshot["checked_at"], snapshot["totals"])
