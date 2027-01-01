"""Verify the Playground's built ZIP downloads with Python 3.10+, without executing their contents."""

import argparse
import json
from html.parser import HTMLParser
from urllib.parse import unquote, urlsplit
from pathlib import Path
import stat
from zipfile import ZipFile


ROOT = Path(__file__).resolve().parents[2]
WORKFLOW = ".github/workflows/arcticc.yml"
TEMPLATES = ("game", "desktop", "microcontroller", "modular")
TASKS = ("ascent", "uptime", "battery", "relay")
INVALID_PARTS = {"", ".", "..", ".git", "__pycache__", "node_modules", "obj", "bin"}


def require(ok, message):
    if not ok:
        raise ValueError(message)


def read(path):
    """Read every member to verify CRCs and reject ambiguous paths on either platform."""
    files = {}
    seen = set()
    with ZipFile(path) as archive:
        for info in archive.infolist():
            name = info.orig_filename
            require(name == info.filename and INVALID_PARTS.isdisjoint(name.split("/"))
                    and "\\" not in name and ":" not in name and not stat.S_ISLNK(info.external_attr >> 16)
                    and name.casefold() not in seen and info.file_size, f"{path.name}: invalid member {name!r}")
            seen.add(name.casefold())
            files[name] = archive.read(info)
    return files


def check_sources(site):
    source = read(site / "source.zip")
    required = {
        "LICENSE", "LICENSING.md", "LICENSES/MIT.txt", "LICENSES/dotnet/LICENSE.TXT",
        "LICENSES/dotnet/THIRD-PARTY-NOTICES.TXT", "ArcticC/Compiler/FreestandingFont.OFL.txt",
        "Lib/LICENSE", "Examples/freestanding-os/LICENSING.md", "ArcticC/ArcticC.csproj", "global.json",
        "playground/ArcticC.Playground.csproj", "playground/Playground.cs", "playground/build.py",
        "playground/runtime/ArcticC.Runtime.csproj", "playground/manual/Manual.csproj",
        "playground/manual/Program.cs", "playground/manual/page.html", "playground/tests/check_downloads.py",
        "playground/browser/static-page.js", "playground/site/export.js", "playground/site/cup.js",
        "playground/tests/export.mjs", "playground/tests/cup.mjs", "docs/web-export.md", "docs/sqlite.md", "docs/relay-cup.md",
        "ArcticC/Compiler/WasmCompiler.cs", "ArcticC/Tooling/ExportCommand.cs", "ArcticC/Runtime/SqliteNative.cs",
        "Examples/sdk/orbit/sound.js", "Examples/sdk/site/main.arcticc", "Examples/sdk/wasm/measure.arcticc",
        "Examples/sdk/orbit/simulation.arcticc", "Examples/sdk/orbit/assets.arcticc", "Examples/sdk/api/stations.arcticc",
        "playground/site/worker.js", "playground/tests/frost-relay.mjs",
        "playground/site/frost-relay.html", "playground/site/frost-relay.css",
        "playground/site/frost-relay.js", "playground/site/frost-scene.js",
        "compiler/windows-x64.txt", "compiler/linux-x64.txt", "compiler/main.arcticc",
        "compiler/bootstrap/build.py", "compiler/examples/report.arcticc", "compiler/tests/native.py",
        "playground/site/index.html", "playground/site/academy.js", "playground/site/projects.js",
        "docs/education.md", "docs/challenges.md", "docs/sdk.md", "docs/github.md", "docs/designer.md", "docs/community.md",
        "playground/site/people.html", "playground/site/people.js", "playground/tests/people.mjs",
        "playground/site/publish.html", "playground/site/publish.js", "playground/site/publish-starter.js",
        "playground/site/publish.css", "playground/tests/publish.mjs", "playground/tests/catalog.mjs",
        "ArcticC/Tooling/GitHubCommand.cs", "ArcticC/Tooling/GitHubPublisher.cs", "ArcticC/Tooling/PlaygroundTransfer.cs",
    }
    require(required <= source.keys(), f"source.zip missing {required - source.keys()}")
    for name in required:
        if not name.startswith("LICENSES/dotnet/"):
            require(source[name] == (ROOT / name).read_bytes(), f"Stale source.zip file: {name}")

    kit = read(site / "browser-kit.zip")
    require({"index.html", "worker.js", "_framework/dotnet.js", "ArcticC-2.2.1.txt", "ArcticC-2.2.0.txt", "LICENSE",
             "LICENSES/dotnet/THIRD-PARTY-NOTICES.TXT", "source.zip"} <= kit.keys(), "Incomplete browser kit")
    require("main.arcticc" not in kit and len(kit["source.zip"]) > 0, "Invalid browser kit")
    for path in ("app.js", "app.css", "index.html", "static-page.js"):
        require(kit[path] == source["playground/browser/" + path], f"Stale app shell: {path}")
    require(kit["worker.js"] == source["playground/site/worker.js"], "Stale worker")
    require((site / "sound.js").read_bytes() == source["Examples/sdk/orbit/sound.js"], "Stale audio renderer")
    community = read(site / "community.zip")
    for name in ("LICENSE", ".gitattributes", "build_registry.py", "registry.py", "challenges.py", "test_contest.py",
                 "metrics.py", "ecosystem.json", "people.py", "people.json", "projects.json", "showcase.py", "contest/play.py",
                 "contest/relay_cup.py", "contest/relay-cup.json", "test_relay_cup.py", "contest/score.py", "starter/" + WORKFLOW):
        require("community/" + name in community, f"community.zip missing {name}")
    require(community == {k: v for k, v in source.items() if k.startswith("community/")},
            "community.zip and source.zip disagree")
    return source


def check_starters(site, source, workflow):
    starter = read(site / "arcticc-starter.zip")
    files = {"main.arcticc", "seating.arcticc", "tests/seating.test.arcticc", "README.md", "LICENSE", WORKFLOW}
    require(starter == {"arcticc-starter/" + p: source["community/starter/" + p].replace(b"\r\n", b"\n")
                        for p in files}, "Unexpected starter content")
    for name in TEMPLATES:
        paths = {"main.arcticc", "arcticc.json", "README.md"}
        if name == "modular":
            paths.update({"src/report.arcticc", "src/distance.arcticc", "tests/trip.test.arcticc"})
        else:
            paths.update({"logic.arcticc", "tests/logic.test.arcticc"})
        if name == "desktop":
            paths.add("layout.arcticui")
        expected = {f"{name}/{p}": source[f"Examples/starters/{name}/{p}"] for p in paths}
        expected[f"{name}/LICENSE"] = source["LICENSES/MIT.txt"]
        for path, data in expected.items():
            require((site / "starters" / (path + ".txt")).read_bytes() == data, f"Wrong preview: {path}")
        require(read(site / f"{name}.zip") == expected, f"Unexpected offline files for {name}")
        expected[f"{name}/{WORKFLOW}"] = workflow
        require(read(site / f"github-{name}.zip") == expected, f"Wrong GitHub files for {name}")

    sdk = read(site / "sdk.zip")
    require(sdk["LICENSE"] == source["LICENSES/MIT.txt"], "Wrong SDK license")
    require({"Examples/sdk/contact/layout.arcticui", "Examples/sdk/contact/main.arcticc",
             "Examples/sdk/sqlite/main.arcticc", "Examples/sdk/wasm/measure.arcticc", "Examples/sdk/orbit/sound.js",
             "Examples/sdk/orbit/index.html", "Examples/sdk/orbit/player.js", "Examples/sdk/api/main.arcticc",
             "Examples/sdk/orbit/assets.arcticc", "Examples/sdk/api/stations.arcticc",
             "Examples/sdk/verify.py", "Examples/sdk/desktop/layout.arcticui",
             "Examples/sdk/desktop/arcticc.json", "README.md"} <= sdk.keys(), "Incomplete SDK")
    require(sdk["Lib/sqlite.arcticc"] == source["Lib/sqlite.arcticc"], "Stale SQLite module")
    require(b'import "../../../Lib/sqlite.arcticc"' in sdk["Examples/sdk/sqlite/main.arcticc"], "SQLite import")
    for module, app in (("page", "site"), ("board", "microcontroller"), ("game", "game"), ("ui", "desktop"), ("web", "web")):
        path = f"Lib/{module}.arcticc"
        require(sdk[path] == source[path], f"Stale SDK module: {module}")
        for script in (f"{app}/main.arcticc", f"tests/{module}.test.arcticc"):
            require(f'import "../../../{path}"'.encode() in sdk[f"Examples/sdk/{script}"],
                    f"Missing portable SDK import: {script}")


class GuideLinks(HTMLParser):
    def __init__(self):
        super().__init__()
        self.ids = set()
        self.links = []

    def handle_starttag(self, tag, attrs):
        for key, value in attrs:
            if key == "id":
                self.ids.add(value)
            if key in ("href", "src") and value:
                self.links.append(value)


def check_offline_links(guide):
    pages = {}
    for name, data in guide.items():
        if name.endswith(".html"):
            pages[name] = GuideLinks()
            pages[name].feed(data.decode("utf-8"))
            pages[name].close()
    for name in ("docs.html", "docs-education.html", "docs-challenges.html"):
        releases = "https://github.com/zannx/ArcticC/releases/"
        downloads = [link for link in pages[name].links if link.startswith(releases)]
        require(downloads and all(link == releases + "latest" for link in downloads),
                f"Use the latest CLI release in {name}: {downloads}")
    for name, page in pages.items():
        for link in page.links:
            url = urlsplit(link)
            if url.scheme in ("https", "http"):
                continue
            target = unquote(url.path) or name
            require(target in guide, f"Missing file in handbook: {name} -> {link}")
            if url.fragment:
                require(target in pages and unquote(url.fragment) in pages[target].ids,
                        f"Missing section in handbook: {name} -> {link}")


def check_lessons(site, source, workflow):
    school = read(site / "school-kit.zip")
    greenhouse = read(site / "rastlinjak.zip")
    lessons = {f"ura{i}.arcticc" for i in range(1, 7)}
    require(set(greenhouse) == lessons | {"cases.json", "check.py", "README.md", "LICENSE"},
            "Unexpected files or missing lessons in the student kit")
    require(school["program-sl.html"] == (site / "program-sl.html").read_bytes(), "Stale lesson plan")
    for name in greenhouse:
        require(greenhouse[name] == school["students/rastlinjak/" + name], f"Stale lesson {name}")
        if name in lessons:
            require(greenhouse[name] != school["solutions/rastlinjak/" + name], f"Leaked solution {name}")
    guide = read(site / "handbook.zip")
    check_offline_links(guide)
    require({"index.html", "LICENSE.txt", "topics.js", "manual.js", "docs-release-2.2.html", "docs-sola.html",
             "docs-desktop.html", "docs-benchmarks.html", "docs-distribution.html"} <= guide.keys(), "Missing guides")
    for name, content in guide.items():
        require(content == (site / "handbook" / name).read_bytes(), f"Stale offline guide {name}")
    contest = read(site / "contest-kit.zip")
    license_text = source["community/LICENSE"].replace(b"\r\n", b"\n")
    require(school["LICENSE"] == contest["LICENSE"] == license_text, "Wrong kit license")
    require("score.py" in contest and not any(".github/" in p or "solutions/" in p for p in contest),
            "Contest requires offline starters and a separate scoring tool")
    workflow = workflow.replace(b"\r\n", b"\n").replace(b"arcticc test tests", b"python3 check.py")
    for lang in ("en", "sl"):
        for role in ("teacher", "worksheet"):
            page = f"{role}-{lang}.html"
            require(school[page] == (site / page).read_bytes(), f"Stale {page}")
        team = f"teams/{lang}/"
        require({f"README-{lang}.md", team + "README.md", team + "play.py"} <= contest.keys(),
                f"Missing {lang} contest tools")
        for task in TASKS:
            name = f"{task}-{lang}"
            challenge = read(site / f"challenge-{name}.zip")
            require(challenge.keys() == {"main.arcticc", "README.md", "cases.json", "check.py", "LICENSE", WORKFLOW}
                    and challenge["LICENSE"] == license_text and challenge[WORKFLOW] == workflow,
                    f"Unexpected {name} challenge files")
            data = json.loads(source[f"community/challenges/{task}/task.json"])
            require(json.loads(challenge["cases.json"]) == data["cases"]
                    and challenge["main.arcticc"].decode().strip() == data[lang]["starter"].strip()
                    and school[f"solutions/{name}/main.arcticc"] != challenge["main.arcticc"],
                    f"Unexpected {name} starter, tests or solution")
            for path, content in challenge.items():
                require(school[f"students/{name}/{path}"] == content, f"School mismatch: {name}/{path}")
                if task != "relay" and path not in ("README.md", WORKFLOW):
                    require(contest[f"{team}{task}/{path}"] == content, f"Contest mismatch: {name}/{path}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--site", type=Path, default=ROOT / "playground/dist")
    site = parser.parse_args().site
    require((site / "privacy.html").read_bytes() == (ROOT / "playground/site/privacy.html").read_bytes()
            and b'href="privacy.html"' in (site / "index.html").read_bytes(),
            "Missing or stale ArcticC privacy policy or Playground link")
    source = check_sources(site)
    workflow = source["community/starter/" + WORKFLOW]
    require(b"contents: read" in workflow and b"sha256sum --check" in workflow
            and b"arcticc check --strict main.arcticc" in workflow and b"arcticc test tests" in workflow,
            "Missing workflow safeguards or tests")
    check_starters(site, source, workflow)
    check_lessons(site, source, workflow)
    print("Verified Playground source, community, SDK, starters, challenge, school and contest downloads.")
