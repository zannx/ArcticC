# SPDX-License-Identifier: MIT
"""Prepare reviewed project links and bundled demos offline. Only the local starter can run."""

import argparse
import json
from pathlib import Path
import re
import stat
import subprocess
from urllib.parse import quote
from zipfile import ZipFile, ZipInfo


HERE = Path(__file__).resolve().parent
STARTER_FILES = ("README.md", "LICENSE", "main.arcticc", "seating.arcticc",
                 "tests/seating.test.arcticc", ".github/workflows/arcticc.yml")
FIELDS = {"id", "name", "name_sl", "kind", "category", "summary", "summary_sl", "repository", "revision",
          "source", "guide", "license", "license_url"}
REPOSITORY = re.compile(r"https://github\.com/([a-zA-Z0-9][a-zA-Z0-9-]*)/([a-zA-Z0-9_.-]+)")
CORE = "https://github.com/zannx/ArcticC"
# Only bundled, single-file programs that use browser-compatible standard modules.
DEMOS = ("Examples/sdk/game/main.arcticc", "Examples/sdk/microcontroller/main.arcticc")


def _unique_keys(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f"Duplicate project field {key!r}")
        result[key] = value
    return result


def _link(base, field, value):
    path, mark, anchor = value.partition("#")
    if mark and (field != "guide" or not re.fullmatch(r"[a-zA-Z0-9_-]+", anchor)):
        raise ValueError(f"Invalid {field} anchor")
    for part in path.split("/"):
        if part in (".", "..") or not re.fullmatch(r"[\w. -]+", part) or part != part.strip():
            raise ValueError(f"Expected a relative repository path for {field}")
    if field == "source" and not path.endswith(".arcticc"):
        raise ValueError("The source must be an .arcticc file")
    return base + quote(path) + mark + anchor


def load_projects(path=HERE / "projects.json"):
    """Return one dict per project with links pinned to its reviewed commit."""
    projects = json.loads(Path(path).read_text(encoding="utf-8"), object_pairs_hook=_unique_keys)
    if not isinstance(projects, list) or not projects:
        raise ValueError("Expected a non-empty project list")
    ids, sources = set(), set()
    for index, project in enumerate(projects, 1):
        if not isinstance(project, dict) or set(project) != FIELDS:
            raise ValueError(f"Project {index} needs exactly the fields {sorted(FIELDS)}")
        for field, value in project.items():
            if not isinstance(value, str) or not value.strip() or not value.isprintable():
                raise ValueError(f"Invalid {field} in project {index}")
        slug = project["id"]
        if not re.fullmatch(r"[a-z0-9]+(?:-[a-z0-9]+)*", slug) or slug in ids:
            raise ValueError(f"Invalid or duplicate project id {slug!r}")
        ids.add(slug)
        match = REPOSITORY.fullmatch(project["repository"])
        if not match or match[2] in (".", "..") or match[2].endswith(".git"):
            raise ValueError(f"Expected a GitHub repository root for {slug}")
        kind = "example" if match[1].lower() == "zannx" else "community"
        if project["kind"] != kind:
            raise ValueError(f"Expected {kind} for {slug}")
        if project["category"] not in ("app", "game"):
            raise ValueError(f"Expected app or game for {slug}")
        if not re.fullmatch(r"[0-9a-f]{40}", project["revision"]):
            raise ValueError(f"Expected a full commit SHA for {slug}")
        if not re.fullmatch(r"[a-zA-Z0-9][a-zA-Z0-9.+-]*", project["license"]):
            raise ValueError(f"Expected a single license identifier for {slug}")
        key = (project["repository"].lower(), project["source"])
        if key in sources:
            raise ValueError(f"Duplicate source in {slug}")
        sources.add(key)
        base = f"{project['repository']}/blob/{project['revision']}/"
        for field in ("source", "guide", "license_url"):
            project[field] = _link(base, field, project[field])
    return projects


def _bundled(root, relative):
    path = root
    for component in relative.split("/"):
        path = path / component
        info = path.lstat()
        if stat.S_ISLNK(info.st_mode) or getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT:
            raise ValueError(f"Refusing a linked path {path}")
    if not stat.S_ISREG(info.st_mode):
        raise ValueError(f"Expected an ordinary file at {path}")
    return path


def catalog():
    """Enrich only the core examples. Never read a file name supplied by a submission."""
    projects = load_projects()
    for item in projects:
        if item["repository"] != CORE:
            continue
        relative = item["source"].removeprefix(f"{CORE}/blob/{item['revision']}/")
        for demo in DEMOS:
            if relative == demo:
                code = _bundled(HERE.parent, demo).read_text(encoding="utf-8")
                if not code.strip() or len(code.encode("utf-16-le")) > 2 * 32768:
                    raise ValueError(f"Invalid Playground demo {demo}")
                item["demo"] = code
        starter = re.fullmatch(r"Examples/starters/(game|desktop|microcontroller)/main\.arcticc", relative)
        if starter:
            item["template"] = starter[1]
        elif relative.startswith("Examples/sdk/"):
            item["bundle"] = "sdk"
        elif relative.startswith("community/"):
            item["bundle"] = "community"
    return projects


def starter_files():
    """Include the workflow explicitly and ignore unrelated local files."""
    for name in STARTER_FILES:
        yield _bundled(HERE, "starter/" + name)


def build_starter(output_path):
    """Build the same small archive from Windows and Linux checkouts."""
    entries = {path.relative_to(HERE / "starter").as_posix(): path.read_text(encoding="utf-8")
               for path in starter_files()}
    with ZipFile(output_path, "x") as archive:
        for relative, content in entries.items():
            item = ZipInfo(f"arcticc-starter/{relative}")
            item.create_system = 3
            item.external_attr = 0o100644 << 16
            archive.writestr(item, content)


def check_starter(executable):
    path = Path(executable)
    if path.suffix == ".dll":
        cli = ["dotnet", path.resolve()]
    else:
        cli = [path.resolve() if path.is_file() else executable]

    def run(*args, expected=0):
        result = subprocess.run([*cli, *args], cwd=HERE / "starter", capture_output=True,
                                text=True, timeout=30, encoding="utf-8")
        if result.returncode != expected:
            raise RuntimeError(f"Unexpected result for {args}\n{result.stdout}{result.stderr}")
        return result

    run("check", "--strict", "main.arcticc")
    run("test", "tests")
    if run("run", "main.arcticc", "--", "52", "6").stdout.strip() != "Tables 9, empty seats 2":
        raise ValueError("Unexpected seating plan")
    if "Capacity" not in run("run", "main.arcticc", "--", "52", "0", expected=1).stderr:
        raise ValueError("Expected a clear invalid capacity diagnostic")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--arcticc", help="Also test the starter with a CLI executable or ArcticC.dll")
    parser.add_argument("--zip", type=Path, help="Build a new ZIP containing the starter and its workflow")
    options = parser.parse_args()
    print(f"Checked {len(load_projects())} project entries")
    if options.arcticc:
        check_starter(options.arcticc)
        print("Checked starter tests, seating plan and invalid input")
    if options.zip:
        build_starter(options.zip)
        print(f"Wrote {options.zip}")
