"""Read-only fallback when code search is unavailable. Never fetch blobs or execute projects."""

from collections import Counter
from http.client import HTTPException, HTTPSConnection
import json
import os
import re
import time
from urllib.parse import quote, urlencode

QUERY = "arcticc in:name,description,readme is:public fork:false"
LIMIT = 50
BUDGET = 90  # seconds per query
MAX_RESPONSE = 8 * 1024 * 1024
FAILURES = (KeyError, TypeError, ValueError, OSError, HTTPException, RecursionError)


class RateLimited(ValueError):
    pass


def github(path):
    headers = {"Accept": "application/vnd.github+json", "User-Agent": "ArcticC-repository-discovery"}
    if token := os.getenv("GH_TOKEN") or os.getenv("GITHUB_TOKEN"):
        headers["Authorization"] = "Bearer " + token
    # Fixed origin, no redirects and no URLs from search responses.
    connection = HTTPSConnection("api.github.com", timeout=8)
    try:
        connection.request("GET", path, headers=headers)
        response = connection.getresponse()
        if response.status in (403, 429):
            raise RateLimited("GitHub repository discovery access or rate limit.")
        if response.status != 200:
            raise ValueError("GitHub repository discovery failed.")
        data = response.read(MAX_RESPONSE + 1)
        if len(data) > MAX_RESPONSE:
            raise ValueError("Unexpectedly large GitHub response.")
        return json.loads(data)
    finally:
        connection.close()


def valid_path(value):
    return (isinstance(value, str) and value.isprintable() and "\\" not in value
            and all(part not in ("", ".", "..") for part in value.split("/")))


def candidate(repo, outside):
    if (not isinstance(repo, dict) or repo.get("private") is not False or repo.get("fork") is not False
            or repo.get("disabled") is not False or repo.get("visibility") != "public"
            or not isinstance(repo.get("owner"), dict)):
        return None
    owner = repo["owner"].get("login")
    name = repo.get("name")
    branch = repo.get("default_branch")
    if (any(type(i) is not int or i <= 0 for i in (repo.get("id"), repo["owner"].get("id")))
            or not isinstance(owner, str) or not re.fullmatch(r"[a-zA-Z0-9][a-zA-Z0-9-]{0,38}", owner)
            or not isinstance(name, str) or not re.fullmatch(r"[a-zA-Z0-9_.-]{1,100}", name)
            or name in (".", "..") or repo.get("full_name") != f"{owner}/{name}"
            or (outside and owner.casefold() == "zannx")
            or not valid_path(branch) or ".." in branch or any(c in branch for c in "?#:%")):
        return None
    return repo["id"], repo["full_name"].casefold(), branch


def valid_sha(value):
    return isinstance(value, str) and re.fullmatch("[0-9a-f]{40}", value) and value != "0" * 40


def sources(tree):
    """Only keep blob IDs from complete trees. Paths never leave this function."""
    if (not isinstance(tree, dict) or tree.get("truncated") is not False or not valid_sha(tree.get("sha"))
            or not isinstance(tree.get("tree"), list)):
        raise ValueError("Incomplete Git tree.")
    paths = {}
    for entry in tree["tree"]:
        if not isinstance(entry, dict) or not valid_path(entry.get("path")):
            raise ValueError("Invalid tree entry.")
        path = entry["path"]
        if (entry["type"] != "blob" or entry["mode"] not in ("100644", "100755")
                or not path.lower().endswith(".arcticc")):
            continue
        if not valid_sha(entry.get("sha")) or path in paths:
            raise ValueError("Invalid or duplicate source entry.")
        paths[path] = entry["sha"]
    return tuple(paths.values())


def sample(outside=False, fetch=None, cache=None):
    """Inspect one best-match page. A shared per-run cache avoids rereading overlapping trees."""
    if fetch is None:
        fetch = github
    if cache is None:
        cache = {}
    deadline = time.monotonic() + BUDGET
    query = QUERY + (" -user:zannx" if outside else "")
    params = urlencode(dict(q=query, per_page=LIMIT))
    try:
        page = fetch("/search/repositories?" + params)
    except FAILURES:
        raise ValueError("Repository search unavailable.") from None
    if (not isinstance(page, dict) or not isinstance(page.get("items"), list)
            or type(page.get("total_count")) is not int or page["total_count"] < 0):
        raise ValueError("Invalid repository search response.")

    warnings = ["repository discovery only, up to 50 name, description or README matches",
                "default-branch filenames only, no source or index verification"]
    items = page["items"][:LIMIT]
    incomplete = page.get("incomplete_results") is not False or len(items) != min(page["total_count"], LIMIT)
    if incomplete:
        warnings.append("incomplete repository search")

    seen_ids, seen_names, blobs = set(), set(), set()
    repositories, owners = Counter(), Counter()
    inspected = 0
    skipped = False
    for repo in items:
        key = candidate(repo, outside)
        if key is None or key[0] in seen_ids or key[1] in seen_names:
            skipped = True
            continue
        ident, name, branch = key
        seen_ids.add(ident)
        seen_names.add(name)
        if key not in cache:
            if time.monotonic() >= deadline:
                warnings.append("discovery time budget reached")
                break
            try:
                cache[key] = sources(fetch(f"/repos/{name}/git/trees/{quote(branch, safe='')}?recursive=1"))
            except RateLimited:
                warnings.append("GitHub access or rate limit reached")
                break
            except FAILURES:
                skipped = True
                continue
        inspected += 1
        matches = cache[key]
        if matches:
            blobs.update(matches)
            repositories[name] = len(matches)
            owners[name.split("/")[0]] += len(matches)
    if not inspected and (items or incomplete):
        raise ValueError("No complete public candidate trees were available.")
    if skipped:
        warnings.append("some candidates skipped or trees unavailable")

    counts = dict(files=sum(repositories.values()), distinct_file_contents=len(blobs),
                  repositories=len(repositories), owners=len(owners),
                  files_by_repository=dict(repositories.most_common()), files_by_owner=dict(owners.most_common()))
    return dict(status="partial", method="repository discovery", query=query, counts=counts, warnings=warnings,
                inspected_trees=inspected)
