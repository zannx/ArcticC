"""Build the static ArcticC playground, its registry and source downloads (Python 3.10+)."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import stat
import subprocess
import sys
import tempfile
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo


HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
sys.path.insert(0, str(ROOT / "community"))
from challenges import build_challenges
from contest.relay_cup import build_cup
from metrics import read_snapshot
from people import directory as people_directory
from showcase import build_starter, catalog, starter_files

REGISTRY = ROOT / "artifacts/community-registry"
PACK = "microsoft.netcore.app.runtime.mono.browser-wasm"
IGNORED = {"bin", "obj", "dist", "artifacts", "node_modules", "__pycache__", "test-results", "playwright-report"}


def regular(path):
    """Treat links, junctions and special files as invalid build inputs."""
    mode = path.lstat()
    if stat.S_ISLNK(mode.st_mode) or getattr(mode, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT:
        raise ValueError(f"Refusing a linked build path: {path}")
    if not (stat.S_ISDIR(mode.st_mode) or stat.S_ISREG(mode.st_mode)):
        raise ValueError(f"Expected an ordinary file or directory: {path}")
    return path


def files(directory, *, sources=False):
    for path in sorted(regular(directory).iterdir()):
        if sources and (path.name.startswith(".") or path.name.lower() in IGNORED):
            continue
        if regular(path).is_dir():
            yield from files(path, sources=sources)
        else:
            yield path


def runtime_notices(assets_file):
    assets = json.loads(assets_file.read_bytes())
    for framework in assets["project"]["frameworks"].values():
        for dep in framework.get("downloadDependencies", []):
            if dep["name"].lower() != PACK:
                continue
            version = re.fullmatch(r"\[(\d+\.\d+\.\d+)(?:,\s*\1)?\]", dep["version"])
            if not version:
                raise ValueError(f"Expected an exact browser runtime version, got {dep['version']}")
            for folder in assets["packageFolders"]:
                pack = Path(folder) / PACK / version[1]
                if pack.is_dir():
                    regular(pack.parent)
                    regular(pack)
                    return {f"LICENSES/dotnet/{name}": regular(pack / name)
                            for name in ("LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT")}
    raise FileNotFoundError("Cannot locate the exact browser-wasm runtime pack used by dotnet publish.")


def select(directory, suffixes, names=()):
    for path in files(directory, sources=True):
        if path.name in names or path.suffix.lower() in suffixes:
            yield path


def sources(site):
    # The registry builder needs the CLI's embedded native and system resources.
    paths = [ROOT / name for name in ("global.json", "LICENSE", "LICENSING.md", "LICENSES/MIT.txt",
             "README.md", "ArcticC/ArcticC.csproj", "ArcticC/Compiler/FreestandingFont.OFL.txt",
             "playground/ArcticC.Playground.csproj", "playground/Playground.cs", "playground/build.py",
             "playground/runtime/ArcticC.Runtime.csproj", "playground/manual/Manual.csproj",
             "playground/manual/Program.cs", "playground/manual/page.html", "playground/manual/index.html")]
    paths.extend(select(HERE / "browser", {".js", ".css", ".html", ".txt"}))
    paths.extend(select(ROOT / "docs", {".md"}))
    paths.append(ROOT / "distribution/nuget/README.md")
    paths.extend(select(ROOT / "compiler", {".arcticc", ".txt", ".py", ".md", ".s"}))
    paths.extend(select(ROOT / "Examples/starters", {".arcticui", ".arcticc"}, {"arcticc.json", "README.md"}))
    paths.extend(sdk_sources())
    paths.extend(select(ROOT / "ArcticC", {".cs", ".s", ".c"}))
    paths.extend(select(ROOT / "Lib", {".arcticc"}, {"LICENSE"}))
    paths.extend(select(ROOT / "Examples/freestanding-os", {".png", ".svg", ".arcticui", ".arcticc"},
                        {"arcticc.json", "LICENSING.md"}))
    paths.extend(select(HERE / "tests", {".js", ".mjs", ".ts", ".arcticc"},
                        {"package.json", "package-lock.json", "README.md", "check_downloads.py"}))
    paths.extend(site)
    if (HERE / "README.md").is_file():
        paths.append(HERE / "README.md")
    return {p.relative_to(ROOT).as_posix(): regular(p) for p in paths}


def sdk_sources():
    yield from select(ROOT / "Examples/sdk", {".arcticc", ".arcticui", ".md", ".html", ".js"}, {"arcticc.json", "verify.py"})


def portable_sdk(stage, destination):
    # The published 1.1.0 CLI predates these built-ins. Ship ordinary local
    # imports with the same implementation for the standalone download.
    modules = ("game", "ui", "web", "board", "page", "sqlite")
    readme = stage / "sdk-readme.md"
    readme.write_text(regular(ROOT / "docs/sdk.md").read_text(encoding="utf-8").replace("](../", "]("),
                      encoding="utf-8", newline="\n")
    entries = {"LICENSE": ROOT / "LICENSES/MIT.txt", "README.md": readme}
    for module in modules:
        entries[f"Lib/{module}.arcticc"] = ROOT / f"Lib/{module}.arcticc"
    for path in sdk_sources():
        name = path.relative_to(ROOT).as_posix()
        if path.suffix == ".arcticc":
            text = path.read_text(encoding="utf-8")
            for module in modules:
                text = text.replace(f'import "std:{module}"', f'import "../../../Lib/{module}.arcticc"')
            path = stage / "sdk" / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(text, encoding="utf-8", newline="\n")
        entries[name] = path
    archive(destination, entries)


def archive(destination, entries, comment=b""):
    with ZipFile(destination, "x") as out:
        for name, path in sorted(entries.items()):
            # Fixed ZIP metadata keeps timestamps and machine-specific paths out of downloads.
            out.writestr(ZipInfo(name), regular(path).read_bytes(), compress_type=ZIP_DEFLATED)
        out.comment = comment


def fingerprint(directory):
    # A previous build can be replaced only if no extra or edited files would be lost.
    digest = hashlib.sha256()
    for path in files(directory):
        if path != directory / "source.zip":
            digest.update(path.relative_to(directory).as_posix().encode() + b"\0")
            digest.update(hashlib.sha256(path.read_bytes()).digest())
    return b"ArcticC playground v1 " + digest.hexdigest().encode()


def check_output(output):
    inputs = (REGISTRY, ROOT / "ArcticC", ROOT / "Lib", ROOT / "Examples", ROOT / "community",
              ROOT / "docs", HERE / "site", HERE / "browser", HERE / "runtime", HERE / "tests", HERE / "manual")
    if output.is_symlink() or any(output == folder or folder in output.parents for folder in inputs):
        raise ValueError(f"Invalid output directory: {output}")
    if output.exists() and any(regular(output).iterdir()):
        download = output / "source.zip"
        if download.is_file():
            with ZipFile(regular(download)) as previous:
                if previous.comment == fingerprint(output):
                    return
        raise ValueError(f"Output contains unrelated or modified files. Choose a new --output directory: {output}")


def build(stage):
    published = stage / "published"
    intermediate = stage / "build"
    # Apply symbol settings to project references too. The runtime assembly
    # otherwise embeds an absolute, machine-specific path to its debug data.
    subprocess.run(["dotnet", "publish", "playground/ArcticC.Playground.csproj", "-c", "Release",
                    "-p:DebugType=none", "-p:DebugSymbols=false", "-p:EnableDefaultContentItems=false",
                    "--artifacts-path", intermediate, "-o", published], cwd=ROOT, check=True)
    notices = runtime_notices(intermediate / "obj/ArcticC.Playground/project.assets.json")
    registry = stage / "registry"
    subprocess.run([sys.executable, "community/build_registry.py", "--output", registry], cwd=ROOT, check=True)

    result = stage / "site"
    result.mkdir()
    framework = published / "wwwroot/_framework"
    if not (framework / "dotnet.js").is_file():
        raise FileNotFoundError("dotnet publish produced no _framework/dotnet.js")
    for path in files(framework):
        target = result / "_framework" / path.relative_to(framework)
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(path, target)

    site = list(select(HERE / "site", {".html", ".js", ".mjs", ".css", ".svg", ".png", ".webp",
                                      ".ico", ".woff2", ".webmanifest", ".arcticc"}, {"robots.txt"}))
    for path in site:
        target = result / path.relative_to(HERE / "site")
        target.parent.mkdir(parents=True, exist_ok=True)
        if target.exists():
            raise ValueError(f"Duplicate site asset: {path}")
        shutil.copyfile(path, target)
    shutil.copyfile(regular(HERE / "browser/static-page.js"), result / "static-page.js")
    shutil.copyfile(regular(ROOT / "Examples/sdk/orbit/sound.js"), result / "sound.js")
    if not (result / "index.html").is_file():
        raise FileNotFoundError("Missing playground/site/index.html")

    subprocess.run(["dotnet", "build", "playground/manual/Manual.csproj", "-c", "Release",
                    "--artifacts-path", intermediate], cwd=ROOT, check=True)
    subprocess.run(["dotnet", intermediate / "bin/Manual/release/Manual.dll", result], cwd=ROOT, check=True)
    handbook = result / "handbook"
    subprocess.run(["dotnet", intermediate / "bin/Manual/release/Manual.dll", handbook, "--standalone"],
                   cwd=ROOT, check=True)
    archive(result / "handbook.zip", {p.name: p for p in files(handbook)})
    projects = catalog()
    packages = json.loads(regular(registry / "catalog.json").read_text(encoding="utf-8"))
    people = people_directory(projects, packages)
    independent = [row for row in projects if row["kind"] == "community"]
    for name, rows in (("projects", projects), ("people", people), ("independent", independent)):
        (result / f"{name}.json").write_text(json.dumps(rows, ensure_ascii=False), encoding="utf-8")
    build_starter(result / "arcticc-starter.zip")
    build_challenges(result)
    build_cup(result)
    examples = {key: regular(ROOT / f"Examples/sdk/{key}/{file}.arcticc").read_text(encoding="utf-8")
                for key, file in (("wasm", "measure"), ("site", "main"))}
    (result / "export-examples.js").write_text("export const programs = " + json.dumps(examples) + ";\n",
                                              encoding="utf-8", newline="\n")
    portable_sdk(stage, result / "sdk.zip")
    (result / "ecosystem.json").write_text(json.dumps(read_snapshot(), ensure_ascii=False, indent=2) + "\n",
                                           encoding="utf-8", newline="\n")
    for template in ("game", "desktop", "microcontroller", "modular"):
        directory = ROOT / "Examples/starters" / template
        assets = ["README.md", "arcticc.json", "main.arcticc"]
        if template == "modular":
            assets.extend(["src/distance.arcticc", "src/report.arcticc", "tests/trip.test.arcticc"])
        else:
            assets.extend(["logic.arcticc", "tests/logic.test.arcticc"])
        if template == "desktop":
            assets.append("layout.arcticui")
        entries = {f"{template}/{name}": directory / name for name in assets}
        entries[f"{template}/LICENSE"] = ROOT / "LICENSES/MIT.txt"
        for name, path in entries.items():
            plain = result / "starters" / (name + ".txt")
            plain.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(regular(path), plain)
        archive(result / f"{template}.zip", entries)
        entries[f"{template}/.github/workflows/arcticc.yml"] = ROOT / "community/starter/.github/workflows/arcticc.yml"
        archive(result / f"github-{template}.zip", entries)

    for path in files(registry):
        target = result / "registry" / path.relative_to(registry)
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(path, target)
    community = {p.relative_to(ROOT).as_posix(): p for p in select(
        ROOT / "community", {".arcticc"}, {"arcticc.json", "arcticc.lock.json", "build_registry.py",
                                          "timings.csv", "readings.csv", "README.md", "LICENSE"})}
    community["community/.gitattributes"] = ROOT / "community/.gitattributes"
    for name in ("SHOWCASE.md", "showcase.py", "test_showcase.py", "projects.json", "people.json", "people.py", "test_people.py"):
        community["community/" + name] = ROOT / "community" / name
    for name in ("challenges.py", "test_contest.py", "test_relay_cup.py", "test_registry_cli.py", "metrics.py", "test_metrics.py", "ecosystem.json", "registry.py", "test_registry.py"):
        community["community/" + name] = ROOT / "community" / name
    for folder in ("registry", "challenges", "education", "contest"):
        for path in select(ROOT / "community" / folder, {".json", ".md", ".py", ".arcticc"}, {"LICENSE"}):
            community[path.relative_to(ROOT).as_posix()] = path
    community.update({p.relative_to(ROOT).as_posix(): p for p in starter_files()})
    archive(result / "community.zip", community)
    full_source = sources(site) | community | notices
    # Keep runtime source and notices with exported apps, including offline copies.
    # This inner archive has no build fingerprint, avoiding a circular digest.
    archive(stage / "source.zip", full_source)
    kit = {p.name: p for p in files(HERE / "browser")}
    kit.update({"worker.js": result / "worker.js", "source.zip": stage / "source.zip"})
    kit.update({p.relative_to(result).as_posix(): p for p in files(result / "_framework")})
    archive(result / "browser-kit.zip", kit | notices | {"LICENSE": ROOT / "LICENSE"})
    archive(result / "source.zip", full_source, fingerprint(result))
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=HERE / "dist", help="static site directory")
    args = parser.parse_args()
    output = args.output.parent.resolve() / args.output.name
    check_output(output)
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="arcticc-web-", dir=output.parent) as temp:
        stage = Path(temp)
        result = build(stage)
        check_output(output)
        previous = stage / "previous"
        if output.exists():
            output.rename(previous)
        try:
            result.rename(output)
        except OSError:
            if previous.exists():
                previous.rename(output)
            raise
    print(f"Built ArcticC playground at {output}")


if __name__ == "__main__":
    main()
