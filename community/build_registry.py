# SPDX-License-Identifier: MIT
"""Build the bundled libraries and curated releases and check fresh consumers."""

import argparse
import csv
import hashlib
import io
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

if __package__:
    from .registry import compiler, publish_catalog
else:
    from registry import compiler, publish_catalog


HERE = Path(__file__).resolve().parent
PROJECTS = ("series", "telemetry", "benchmark-report", "sensor-report")


def run(*args, rejected=None):
    cmd = [str(arg) for arg in args]
    proc = subprocess.run(cmd, encoding="utf-8", errors="replace", capture_output=True, timeout=180)
    if rejected is not None:
        if proc.returncode == 0 or rejected not in proc.stderr:
            raise RuntimeError(f"Expected rejection containing {rejected!r} from {cmd}\n{proc.stdout}{proc.stderr}")
    elif proc.returncode:
        raise RuntimeError(f"Failed {cmd}\n{proc.stdout}{proc.stderr}")
    return proc.stdout


def check_benchmarks(output):
    rows = list(csv.reader(io.StringIO(output)))
    if rows != [
        ["case", "trials", "baseline_ms", "current_ms", "change_percent", "current_sd_ms"],
        ["parse, small", "3", "10", "8", "-20", "1"],
        ["render", "2", "50", "55", "10", "5.66"],
        ["startup", "1", "40", "40", "0", ""],
    ]:
        raise ValueError(f"Unexpected benchmark report\n{output}")


def check_sensors(output):
    data = json.loads(output)
    if data != {
        "west": dict(count=6, minimum=18, maximum=27, mean=23, timeMean=23.75, coveredSeconds=20,
                     ignored=0, gaps=1, alarms=2, highSeconds=15, high=True),
        "east, mezzanine": dict(count=2, minimum=20, maximum=22, mean=21, timeMean=20, coveredSeconds=10,
                                ignored=1, gaps=0, alarms=0, highSeconds=0, high=False),
    }:
        raise ValueError(f"Unexpected sensor report\n{output}")


def build(stage, options):
    registry = stage / "registry"
    if options.arcticc:
        cli = compiler(options.arcticc)
    else:
        build_dir = stage / "build"
        run("dotnet", "build", HERE.parent / "ArcticC/ArcticC.csproj", "-c", "Release",
            "--artifacts-path", build_dir)
        cli = ["dotnet", build_dir / "bin/ArcticC/release/ArcticC.dll"]
    print(run(*cli, "--version").strip(), flush=True)

    def pkg(*args):
        return run(*cli, "pkg", *args, "--registry", registry)

    # Work in fresh project copies. Never rely on already installed sources.
    for name in PROJECTS:
        project = stage / name
        shutil.copytree(HERE / name, project, ignore=shutil.ignore_patterns(".arcticc"))
        if name != "series":
            pkg("restore", "--locked", "--project", project)
        if name in ("series", "telemetry"):
            for test in (project / "tests").glob("*.test.arcticc"):
                run(*cli, "check", "--strict", test)
            print(run(*cli, "test", project / "tests").strip(), flush=True)
            print(pkg("publish", "--project", project).strip(), flush=True)
        run(*cli, "fmt", "--check", project)

    # Verify both discovery and transitive lock generation in a new project.
    fresh = stage / "consumer"
    pkg("add", "telemetry", "--project", fresh)
    if (fresh / "arcticc.lock.json").read_bytes() != (stage / "sensor-report/arcticc.lock.json").read_bytes():
        raise ValueError("A fresh installation produced a different dependency graph.")
    print(pkg("list", "--project", fresh).strip(), flush=True)

    for name, args, check in (
        ("benchmark-report", ["timings.csv"], check_benchmarks),
        ("sensor-report", ["readings.csv", "25", "21", "10"], check_sensors),
    ):
        project = stage / name
        entry = project / "main.arcticc"
        inputs = [project / args[0], *args[1:]]
        run(*cli, "check", "--strict", entry)
        check(run(*cli, "run", entry, "--", *inputs))
        print(f"Verified {name} with the interpreter", flush=True)
        if options.native:
            binary = project / ("report.exe" if os.name == "nt" else "report")
            flags = ["--gcc", options.gcc] if options.gcc else []
            # Smoke-test generated code without long GCC optimization passes.
            run(*cli, "compile", entry, "--debug", "-o", binary, *flags)
            check(run(binary, *inputs))
            print(f"Verified {name} with GCC", flush=True)

    bad = stage / "invalid.csv"
    bad.write_text("case,baseline_ms,current_ms\nbad,0,1\n", encoding="utf-8")
    run(*cli, "run", stage / "benchmark-report/main.arcticc", "--", bad, rejected="positive baseline")
    bad.write_text("sensor,second,value\nbad,no-time,32\n", encoding="utf-8")
    run(*cli, "run", stage / "sensor-report/main.arcticc", "--", bad, "25", "21", "10",
        rejected="timestamp in record 2")

    # Finish all execution tests before introducing third-party source.
    entries = publish_catalog(stage, registry, cli)
    print(f"Verified {len(entries)} catalog entries and their archive digests", flush=True)
    shutil.copyfile(HERE / "LICENSE", registry / "LICENSE.txt")
    index = json.loads((registry / "index.json").read_bytes())
    for key, digest in index.items():
        name, version = key.split("@")
        archive = (registry / name / f"{version}.json").read_bytes()
        if hashlib.sha256(archive).hexdigest() != digest:
            raise ValueError(f"Index digest does not match {key}")
    return registry


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--arcticc", type=Path, help="use an existing ArcticC executable or DLL")
    parser.add_argument("--output", type=Path, default=HERE.parent / "artifacts/community-registry")
    parser.add_argument("--native", action="store_true", help="compile and run both applications with GCC")
    parser.add_argument("--gcc", type=Path, help="explicit compiler for --native")
    options = parser.parse_args()
    if options.gcc and not options.native:
        parser.error("--gcc requires --native")
    output = options.output.absolute()
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="community-", dir=output.parent) as temp:
        registry = build(Path(temp), options)
        if output.exists():
            expected = {p.relative_to(registry) for p in registry.rglob("*") if p.is_file()}
            existing = {p.relative_to(output) for p in output.rglob("*") if p.is_file()}
            if existing != expected or any((registry / p).read_bytes() != (output / p).read_bytes() for p in expected):
                raise SystemExit("Output already exists and differs. Choose a new --output directory.")
        else:
            registry.rename(output)
    print(f"Verified registry at {output}")


if __name__ == "__main__":
    main()
