"""Inspect public .arcticc usage with GitHub's read-only REST code search."""

import argparse
from collections import Counter
from datetime import datetime, timezone
from http.client import HTTPSConnection, HTTPException
import json
import os
from pathlib import Path
from urllib.parse import urlencode

# The legacy REST endpoint requires a search term. Match "arcticc" in the path
# so files need no specific keywords, including in the Slovenian dialect.
QUERY = "arcticc in:path extension:arcticc"
WEB = "https://github.com/search?type=code&q=NOT+is%3Afork+path%3A*.arcticc"


class SearchHttpError(ValueError):
    """Expose an HTTP status without passing on response data or request headers."""

    def __init__(self, status):
        self.status = status
        super().__init__(f"GitHub code search returned HTTP {status}. Check authentication and rate limits.")


def fetch_page(number, query=QUERY):
    headers = {"Accept": "application/vnd.github+json", "User-Agent": "ArcticC-adoption-check"}
    token = os.environ.get("GH_TOKEN") or os.environ.get("GITHUB_TOKEN")
    if token:
        headers["Authorization"] = "Bearer " + token
    connection = HTTPSConnection("api.github.com", timeout=30)
    try:
        params = urlencode({"q": query, "per_page": 100, "page": number})
        connection.request("GET", "/search/code?" + params, headers=headers)
        response = connection.getresponse()
        if response.status != 200:
            raise SearchHttpError(response.status)
        return json.load(response)
    finally:
        connection.close()


def search(fetch=fetch_page):
    for number in range(1, 11):
        page = fetch(number)
        yield page
        if not page["items"] or number * 100 >= page["total_count"]:
            break


def summarize(pages, exclude, query=QUERY):
    files = {}
    incomplete = False
    expected, received = None, 0
    excluded_owners = {name.casefold() for name in exclude}
    for page in pages:
        if (not isinstance(page, dict) or not isinstance(page.get("items"), list)
                or type(page.get("total_count")) is not int or page["total_count"] < 0):
            raise ValueError("Expected GitHub REST code search responses.")
        if expected is not None and page["total_count"] != expected:
            incomplete = True  # Search results changed while paging.
        expected = max(expected or 0, page["total_count"])
        incomplete |= page.get("incomplete_results") is not False
        received += len(page["items"])
        previous = set(files)
        for item in page["items"]:
            if not isinstance(item, dict) or not isinstance(item.get("repository"), dict):
                raise ValueError("Invalid REST search item.")
            repo = item.get("repository") or {}
            # Never include paths or metadata for private, forked or unverified entries.
            if repo.get("private") is not False or repo.get("fork") is not False:
                continue
            if repo.get("visibility", "public") != "public":
                continue
            if not all(isinstance(value, str) and value for value in (repo["full_name"], item["path"], item["sha"])):
                raise ValueError("Invalid public search item.")
            name = repo["full_name"].casefold()
            path = item["path"]
            if path.lower().endswith(".arcticc") and name.count("/") == 1:
                incomplete |= (name, path) in previous
                files[name, path] = item["sha"]
    if expected is None:
        raise ValueError("No search response was received.")

    def counts(selected):
        repositories = Counter(name for name, path in selected)
        owners = Counter(name.split("/")[0] for name, path in selected)
        return {
            "files": len(selected),
            "distinct_file_contents": len(set(selected.values())),
            "repositories": len(repositories),
            "owners": len(owners),
            "files_by_owner": dict(owners.most_common()),
            "files_by_repository": dict(repositories.most_common()),
        }

    return {
        "query": query,
        "review_in_browser": WEB,
        "rest_incomplete": incomplete or received != expected,
        "rest_result_cap_exceeded": expected > 1000,
        "public_nonfork_sample": counts(files),
        "excluded_owners": sorted(excluded_owners),
        "remaining_sample": counts({key: sha for key, sha in files.items()
                                     if key[0].split("/")[0] not in excluded_owners}),
        "limitations": "The REST sample cannot establish last-year indexing or independent adoption. "
                       "Review public web search results and project provenance manually.",
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--live", action="store_true", help="query api.github.com, using GH_TOKEN or GITHUB_TOKEN")
    source.add_argument("--input", type=Path, help="replay one REST JSON response or a JSON array of pages")
    parser.add_argument("--exclude-owner", action="append", default=["zannx"],
                        help="additional account to remove from the second breakdown, repeatable")
    args = parser.parse_args()
    try:
        if args.live:
            pages = search()
        else:
            data = json.loads(args.input.read_bytes())
            pages = data if isinstance(data, list) else [data]
            if not pages:
                raise ValueError("No API pages supplied.")
        result = summarize(pages, args.exclude_owner)
        result["source"] = "live" if args.live else "replay"
        if args.live:
            result["observed_utc"] = datetime.now(timezone.utc).isoformat()
        print(json.dumps(result, indent=2))
    except (KeyError, TypeError, ValueError, OSError, HTTPException) as error:
        parser.exit(1, f"No adoption count available: {error}\n")


if __name__ == "__main__":
    main()
