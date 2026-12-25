#!/usr/bin/env python3
"""Build the hosted compiler and runtime in an existing x64 bootstrap directory."""
import argparse
import hashlib
import io
import os
from pathlib import Path
import platform
import shutil
import subprocess
import sys
import tempfile
from urllib.request import urlopen
import zipfile

HERE = Path(__file__).resolve().parent
RUNTIME = HERE.parents[1] / "ArcticC/Compiler"
WINDOWS = sys.platform == "win32"
SUFFIX = ".exe" if WINDOWS else ""

# SQLite 3.55.0, public domain. Archive size and SHA3-256 from
# https://www.sqlite.org/download.html. These pins are part of host_manifest.
SQLITE_SOURCE = "sqlite-amalgamation-3550000"
SQLITE_URL = f"https://www.sqlite.org/2026/{SQLITE_SOURCE}.zip"
SQLITE_SIZE = 3076745
SQLITE_SHA3 = "d1ae05ff834bde94ce8d795034d3727ea12fae09711b96703539ba580b824214"

# Match NativeCompiler.WriteCompilerInput. HTTP and crypto are enabled at
# compile time only for the full runtime, so other Linux builds need neither.
FEATURES = ("FORMATS", "NETWORK", "TIME", "WORKERS")
SOURCES = (
    "NativeRuntime.c", "NativeCollections.c", "NativeFileSystem.c", "NativeMemory.c",
    "NativeStandard.c", "NativeWorkers.c", "NativeStandardDiff.c", "NativeStandardPath.c",
    "NativeStandardGlob.c", "NativeStandardData.c", "NativeStandardNetwork.c",
    "NativeStandardTimeCrypto.c", "NativeStandardSqlite.c", "NativeHosted.c", "NativeHostedWeb.c",
)


def prepare_sqlite(work, archive):
    with (archive.open("rb") if archive else urlopen(SQLITE_URL, timeout=60)) as stream:
        data = stream.read(SQLITE_SIZE + 1)
    if hashlib.sha3_256(data).hexdigest() != SQLITE_SHA3:
        raise RuntimeError(f"SQLite SHA3-256 mismatch for {archive or SQLITE_URL}. Expected {SQLITE_SHA3}.")
    with zipfile.ZipFile(io.BytesIO(data)) as package:
        for name in ("sqlite3.c", "sqlite3.h"):
            (work / name).write_bytes(package.read(f"{SQLITE_SOURCE}/{name}"))


def runtime_source(static_sqlite):
    parts = [f"#define ARCTICC_ENABLE_{feature} 1\n" for feature in FEATURES]
    if static_sqlite:
        parts.append("#define ARCTICC_STATIC_SQLITE 1\n")
    for name in SOURCES:
        parts.append(f'#line 1 "{name}"\n')
        parts.append((RUNTIME / name).read_text(encoding="utf-8-sig") + "\n")
    return "".join(parts).encode("utf-8")


def host_manifest(directory, names, source):
    # Compare normalized source across Windows and Linux checkouts.
    inputs = Path(__file__).read_text(encoding="utf-8").encode() + source
    lines = [f"{hashlib.sha256(inputs).hexdigest()}  sources\n"]
    for name in names:
        digest = hashlib.sha256((directory / name).read_bytes()).hexdigest()
        lines.append(f"{digest}  {name}\n")
    return "".join(lines).encode("ascii")


def build(args):
    out = args.out.resolve()
    windows = args.verify == "windows" if args.verify else WINDOWS
    names = ("host.exe",) if windows else ("host", "host-basic")
    manifest = names[0] + ".sha256"
    source_bytes = runtime_source(args.static_sqlite)
    if args.verify:
        if (not all((out / name).is_file() for name in (*names, manifest)) or
                (out / manifest).read_bytes() != host_manifest(out, names, source_bytes)):
            mode = " --static-sqlite" if args.static_sqlite else ""
            raise RuntimeError(f"Missing or stale {args.verify} runtime. On {args.verify} run "
                               f"python -B compiler/hosted/build.py{mode} --out <bootstrap directory>")
        return

    compiler = args.compiler.resolve() if args.compiler else out / ("arcticc" + SUFFIX)
    if not args.host_only and not compiler.is_file():
        raise RuntimeError(f"Missing {compiler}. First run compiler/bootstrap/build.py --out {out} "
                           "or pass --compiler PATH to a standalone compiler.")
    gcc = shutil.which(args.gcc)
    if not gcc:
        raise RuntimeError("GCC is required to build the runtime. Specify its executable with --gcc.")
    gcc = Path(gcc).resolve()
    env = os.environ.copy()
    env["PATH"] = str(gcc.parent) + os.pathsep + env.get("PATH", "")
    flags = ["-static", "-municode", "-Wl,--no-insert-timestamp"] if WINDOWS else ["-pthread"]
    libraries = ["-lws2_32", "-lwinhttp", "-lbcrypt"] if WINDOWS else ["-lcurl", "-lcrypto"]
    out.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=out) as tmp:
        work = Path(tmp)
        if not args.host_only:
            lower = work / ("lower" + SUFFIX)
            subprocess.run([compiler, HERE / "lower.arcticc", "-o", lower], check=True)
        source = work / "host.c"
        source.write_bytes(source_bytes)
        sqlite = [] if WINDOWS else ["-ldl"]
        if args.static_sqlite:
            prepare_sqlite(work, args.sqlite_archive)
            # Use a stable source filename and share the object across both Linux hosts.
            subprocess.run([gcc, "-std=gnu11", "-m64", "-Os", "-DSQLITE_THREADSAFE=1",
                            "-DSQLITE_OMIT_LOAD_EXTENSION", "-c", "sqlite3.c", "-o", "sqlite3.o"],
                           cwd=work, env=env, check=True)
            sqlite = [work / "sqlite3.o"]
        command = [gcc, "-std=c11", "-m64", "-O2", "-s", "-DARCTICC_HOSTED=1", *flags]
        for name in names:
            full = name != "host-basic"
            features = ["-DARCTICC_ENABLE_HTTP=1", "-DARCTICC_ENABLE_CRYPTO=1"] if full else []
            subprocess.run([*command, *features, source, *sqlite, "-o", work / name, "-lm",
                            *(libraries if full else [])], env=env, check=True)
        (work / manifest).write_bytes(host_manifest(work, names, source_bytes))
        if not args.host_only:
            lower.replace(out / lower.name)
        for name in (*names, manifest):
            (work / name).replace(out / name)
    print(f"Built hosted assets in {out}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True, help="bootstrap or native asset directory")
    parser.add_argument("--compiler", type=Path, help="standalone arcticc (defaults to the one in --out)")
    parser.add_argument("--gcc", default="gcc", help="native GCC for the runtime")
    parser.add_argument("--static-sqlite", action="store_true",
                        help="build or verify a host with SQLite linked in (downloads pinned source at build time)")
    parser.add_argument("--sqlite-archive", type=Path,
                        help=f"use a local {SQLITE_SOURCE}.zip for an offline --static-sqlite build")
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--host-only", action="store_true", help="rebuild only the runtime")
    mode.add_argument("--verify", choices=["windows", "linux"], help="verify a prebuilt runtime for release")
    args = parser.parse_args()
    if args.sqlite_archive and (args.verify or not args.static_sqlite):
        parser.error("--sqlite-archive requires --static-sqlite and cannot be used with --verify")
    if not args.verify and (sys.platform not in ("linux", "win32") or
                            platform.machine().lower() not in ("x86_64", "amd64")):
        parser.error("build hosted assets on Windows or Linux x86-64")
    try:
        build(args)
    except (OSError, RuntimeError, subprocess.CalledProcessError) as exc:
        parser.exit(1, f"{exc}\n")


if __name__ == "__main__":
    main()
