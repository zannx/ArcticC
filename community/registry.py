# SPDX-License-Identifier: MIT
"""Prepare a library for review, or check that a PR only adds releases."""

import argparse
import hashlib
import json
from pathlib import Path
import re
import shutil
import stat
import subprocess
import tempfile

HERE = Path(__file__).resolve().parent
RELEASES = HERE / "registry"
UPSTREAM = "https://github.com/zannx/ArcticC"
BUNDLED = {
    "series": ("794208bf1e67b71840c31ebc3e98bcebf8131e616601541ae32a95ec9752ba3a",
               "Summarize numeric samples and merge groups using constant storage.",
               "Izračunaj statistiko vzorcev in združi skupine brez shranjevanja vseh meritev."),
    "telemetry": ("3367b6fbe8146ec8e31807eb5bda7a5fe93edc0ed164879ef77e6c71f0764db5",
                  "Track irregular measurements, gaps and alarm thresholds.",
                  "Spremljaj neredne meritve, prekinitve in pragove alarmov."),
}
NOTICE = (HERE / "LICENSE").read_text(encoding="utf-8").strip().split("\n\n", 2)[2]
LIMIT = 4 * 1024 * 1024


def require(condition, message):
    if not condition:
        raise ValueError(message)


def regular(path, directory=False):
    mode = path.lstat()
    require(not getattr(mode, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT
            and (stat.S_ISDIR if directory else stat.S_ISREG)(mode.st_mode),
            f"Expected an ordinary {'directory' if directory else 'file'} at {path}")
    return mode.st_size


def read(path, limit=65536):
    require(regular(path) <= limit, f"Size limit exceeded at {path}")
    return path.read_text(encoding="utf-8")


def load(path):
    def unique(pairs):
        obj = dict(pairs)
        require(len(obj) == len(pairs), f"Duplicate JSON field in {path}")
        return obj

    data = json.loads(read(path), object_pairs_hook=unique)
    require(isinstance(data, dict), f"Expected a JSON object at {path}")
    return data


def write(path, data):
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")


def identity(project):
    manifest = load(project / "arcticc.json")
    package = manifest.get("package")
    require(manifest.keys() <= {"package", "packages"} and isinstance(package, dict)
            and package.keys() == {"name", "version"} and isinstance(manifest.get("packages", {}), dict),
            "Use only package (name and version) and optional packages in arcticc.json")
    name, version = package["name"], package["version"]
    require(isinstance(name, str) and re.fullmatch(r"[a-z][a-z0-9_-]{0,63}", name)
            and not re.fullmatch(r"con|prn|aux|nul|com[1-9]|lpt[1-9]", name)
            and name not in BUNDLED, "Invalid or reserved package name")
    require(isinstance(version, str) and re.fullmatch(r"[0-9]{1,10}(\.[0-9]{1,10}){2}", version),
            "Expected an exact version such as 1.0.0")
    return name, version


def metadata(data, name, version, owners):
    require(data.keys() == {"repository", "revision", "summary", "summary_sl", "license", "sha256"}
            and data["license"] == "MIT", "Expected MIT release metadata")
    repo, revision = data["repository"], data["revision"]
    pattern = r"https://github\.com/([A-Za-z0-9][A-Za-z0-9-]{0,38})/([A-Za-z0-9_.-]{1,100})"
    match = isinstance(repo, str) and re.fullmatch(pattern, repo)
    require(match and match[2] not in {".", ".."} and not repo.endswith(".git"),
            "Expected https://github.com/owner/repository")
    require(owners.setdefault(name, repo.lower()) == repo.lower(), f"Different repositories claim {name}")
    if name == "sensor-units":
        require(repo == UPSTREAM and revision is None, "Reserved in-tree library")
        source = f"{repo}/tree/master/community/registry/{name}/{version}"
    else:
        require(repo.lower() != UPSTREAM.lower(), "Provide your own public repository")
        require(isinstance(revision, str) and re.fullmatch(r"[0-9a-f]{40}", revision)
                and revision != "0" * 40, "Pin the complete upstream commit SHA")
        source = f"{repo}/tree/{revision}"
    for field in ("summary", "summary_sl"):
        value = data[field]
        require(isinstance(value, str) and value.isprintable() and value == value.strip()
                and len(value) <= 180 and (value or field == "summary_sl"), f"Invalid {field}")
    return dict(data, name=name, version=version, author=match[1], source=source, bundled=False)


def sources(folder, depth=1):
    require(depth <= 64, "Source tree exceeds 64 levels")
    regular(folder, directory=True)
    for path in sorted(folder.iterdir()):
        require(re.fullmatch(r"[A-Za-z0-9_-][A-Za-z0-9._-]*", path.name), f"Invalid path {path}")
        if stat.S_ISDIR(path.lstat().st_mode):
            yield from sources(path, depth + 1)
        else:
            require(path.suffix == ".arcticc", f"Unexpected file {path}")
            yield path


def snapshot(project, destination, embed_notice=False):
    """Only copy reviewed inputs. Never traverse a cache, a link or an extra project directory."""
    notice = read(project / "LICENSE").strip()
    require(re.fullmatch(r"MIT License\n\nCopyright \(c\) [0-9]{4} [^\n°]+\n\n" + re.escape(NOTICE), notice),
            "Use community/LICENSE with your copyright year and holder")
    destination.mkdir(parents=True)
    write(destination / "arcticc.json", load(project / "arcticc.json"))
    (destination / "LICENSE").write_text(notice + "\n", encoding="utf-8", newline="\n")
    header = f"°\n{notice}\n°\n"
    total = 0
    for count, path in enumerate(sources(project / "src"), 1):
        total += regular(path)
        require(count <= 256 and total <= LIMIT, "Package exceeds 256 modules or 4 MiB")
        text = read(path, LIMIT)
        if embed_notice and not text.startswith(header):
            text = header + text
        target = destination / path.relative_to(project)
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(text, encoding="utf-8", newline="\n")


def compiler(path):
    return ["dotnet", path] if Path(path).suffix.lower() == ".dll" else [path]


def invoke(cli, *args):
    result = subprocess.run([*cli, *args], capture_output=True, timeout=90,
                            encoding="utf-8", errors="replace")
    if result.returncode:
        raise ValueError(f"ArcticC failed ({args[0]})\n{result.stderr}{result.stdout}")


def publish_catalog(stage, registry, cli, releases=RELEASES, candidate=None):
    """Publish into a fresh staging directory. Never run a submitted program or follow its URL."""
    catalog = []
    owners = {}
    for name, (digest, summary, summary_sl) in BUNDLED.items():
        revision = "e91e5842d612a8cdb874fbd947da3a85b2630e28"
        archive = registry / name / "1.0.0.json"
        if not archive.exists():
            invoke(cli, "pkg", "publish", "--project", HERE / name, "--registry", registry)
        require(hashlib.sha256(archive.read_bytes()).hexdigest() == digest, f"Changed bundled {name}")
        catalog.append(dict(name=name, version="1.0.0", summary=summary, summary_sl=summary_sl,
                            author="zannx", repository=UPSTREAM, revision=revision, license="MIT",
                            source=f"{UPSTREAM}/tree/{revision}/community/{name}", bundled=True,
                            sha256=digest, dependencies=json.loads(archive.read_bytes())["packages"]))

    regular(releases, directory=True)
    projects = []
    for group in sorted(releases.iterdir()):
        regular(group, directory=True)
        projects.extend(sorted(group.iterdir()))
    if candidate:
        projects.append(candidate)
    for project in projects:
        regular(project, directory=True)
        name, version = identity(project)
        require((name, version) == (project.parent.name, project.name), f"Wrong path for {name}@{version}")
        require({item.name for item in project.iterdir()} == {"arcticc.json", "src", "LICENSE", "metadata.json"},
                f"Unexpected release contents in {project}")
        meta = load(project / "metadata.json")
        entry = metadata(meta, name, version, owners)
        target = stage / "review" / name / version
        snapshot(project, target, embed_notice=True)
        invoke(cli, "pkg", "publish", "--project", target, "--registry", registry)
        archive = (registry / name / f"{version}.json").read_bytes()
        digest = hashlib.sha256(archive).hexdigest()
        data = json.loads(archive)
        require(set(data["files"]) == {p.relative_to(target / "src").as_posix() for p in sources(target / "src")},
                f"Remove unused source files in {project}")
        if project == candidate:
            meta["sha256"] = entry["sha256"] = digest
            write(project / "metadata.json", meta)
        require(meta["sha256"] == digest, f"Archive digest mismatch for {name}@{version}")
        catalog.append(dict(entry, dependencies=data["packages"]))

    # All releases now exist, including dependencies later in alphabetical order.
    for entry in catalog:
        if entry["bundled"]:
            continue
        name, version = entry["name"], entry["version"]
        consumer = stage / "installed" / name / version
        invoke(cli, "pkg", "add", f"{name}@{version}", "--project", consumer, "--registry", registry)
        invoke(cli, "pkg", "restore", "--locked", "--project", consumer, "--registry", registry)
        importer = consumer / "check.arcticc"
        importer.write_text(f'import "dep:{name}" as lib;\n', encoding="utf-8")
        invoke(cli, "check", "--strict", importer)
    write(registry / "catalog.json", catalog)
    return catalog


def prepare(project, data, cli, releases=RELEASES):
    regular(project, directory=True)
    name, version = identity(project)
    destination = releases / name / version
    require(not destination.exists(), f"{name}@{version} already exists. Increment the version.")
    with tempfile.TemporaryDirectory() as temp:
        stage = Path(temp)
        candidate = stage / "candidate" / name / version
        snapshot(project, candidate)
        write(candidate / "metadata.json", data)
        publish_catalog(stage, stage / "registry", cli, releases, candidate)
        shutil.copytree(candidate, destination)
    return destination


def check_history(base, root=HERE.parent):
    require(re.fullmatch(r"[a-f0-9]{40}", base), "Expected full base commit SHA")

    def paths(*args):
        return {b"/".join(p.split(b"/", 4)[:4])
                for p in subprocess.check_output(["git", *args, "--", "community/registry"],
                                                 cwd=root).split(b"\0") if p}

    existing = paths("ls-tree", "-r", "--name-only", "-z", base)
    touched = paths("diff", "--no-renames", "--name-only", "-z", base, "HEAD")
    require(not existing & touched, "Published releases cannot change. Add a new version.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="action", required=True)
    add = commands.add_parser("prepare", help="prepare a package from the root of a local repository")
    add.add_argument("project", type=Path)
    add.add_argument("--repository", required=True)
    add.add_argument("--revision", required=True)
    add.add_argument("--summary", required=True)
    add.add_argument("--summary-sl", default="")
    add.add_argument("--arcticc", default="arcticc", help="path to the ArcticC executable or DLL")
    history = commands.add_parser("check-history")
    history.add_argument("base")
    args = parser.parse_args()
    try:
        if args.action == "check-history":
            check_history(args.base)
        else:
            data = dict(repository=args.repository, revision=args.revision, summary=args.summary,
                        summary_sl=args.summary_sl, license="MIT", sha256=None)
            print("Ready for review at", prepare(args.project, data, compiler(args.arcticc)))
    except (OSError, ValueError, subprocess.SubprocessError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    main()
