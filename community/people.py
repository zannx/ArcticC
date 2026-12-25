# SPDX-License-Identifier: MIT
"""Compile author pages from reviewed project and registry records. No remote lookups."""

import json
from pathlib import Path
import re
from showcase import _unique_keys

PROFILES = Path(__file__).with_name("people.json")


def validate_text(row, names, limit):
    for name in names:
        text = row[name]
        if (not isinstance(text, str) or not text.isprintable() or not text.strip()
                or text != text.strip() or len(text) > limit):
            raise ValueError(f"Invalid {name} in community profile")


def directory(projects, libraries, profiles=PROFILES):
    accounts = {}

    def owner_of(item):
        owner = item["repository"].split("/")[3]
        if not re.fullmatch(r"[a-zA-Z0-9][a-zA-Z0-9-]{0,38}", owner):
            raise ValueError("Invalid GitHub account")
        return accounts.setdefault(owner.lower(), {"owner": owner, "projects": [], "libraries": [], "tasks": []})

    for project in projects:
        owner_of(project)["projects"].append(project["id"])
    for package in libraries:
        account = owner_of(package)
        if package["author"].lower() != account["owner"].lower():
            raise ValueError("Library author differs from repository owner")
        if package["name"] not in account["libraries"]:
            account["libraries"].append(package["name"])

    rows = json.loads(profiles.read_text(encoding="utf-8"), object_pairs_hook=_unique_keys)
    if not isinstance(rows, list):
        raise ValueError("Expected a list of profiles")
    for row in rows:
        if not isinstance(row, dict) or set(row) != {"owner", "bio", "bio_sl", "tasks"}:
            raise ValueError("Unexpected profile fields")
        validate_text(row, ["owner", "bio", "bio_sl"], 240)
        account = accounts.get(row["owner"].lower())
        if not account or "bio" in account:
            raise ValueError("Unknown or duplicate profile owner")
        if not isinstance(row["tasks"], list):
            raise ValueError("Expected a list of tasks")
        seen = set()
        for task in row["tasks"]:
            if not isinstance(task, dict) or set(task) != {"project", "area", "title", "title_sl", "detail", "detail_sl"}:
                raise ValueError("Unexpected task fields")
            validate_text(task, ["project", "area", "title", "title_sl"], 100)
            validate_text(task, ["detail", "detail_sl"], 500)
            if task["project"] not in account["projects"] or task["project"] in seen:
                raise ValueError("Duplicate project or task belongs to another account")
            seen.add(task["project"])
            if task["area"] not in {"game", "ui", "web", "tests", "docs", "hardware"}:
                raise ValueError("Unknown task area")
        account.update(bio=row["bio"], bio_sl=row["bio_sl"], tasks=row["tasks"])
    return [accounts[key] for key in sorted(accounts)]
