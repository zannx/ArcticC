#!/usr/bin/env python3
"""Build the hosted compiler and runtime in an existing x64 bootstrap directory."""
import argparse
import hashlib
import os
from pathlib import Path
import platform
import shutil
import subprocess
import sys
import tempfile

HERE = Path(__file__).resolve().parent
RUNTIME = HERE.parents[1] / "ArcticC/Compiler"
WINDOWS = sys.platform == "win32"
SUFFIX = ".exe" if WINDOWS else ""

# Match NativeCompiler.WriteCompilerInput. HTTP and crypto are enabled at
# compile time only for the full runtime, so other Linux builds need neither.
FEATURES = ("FORMATS", "NETWORK", "TIME", "WORKERS")
SOURCES = (
    "NativeRuntime.c", "NativeCollections.c", "NativeFileSystem.c", "NativeMemory.c",
    "NativeStandard.c", "NativeWorkers.c", "NativeStandardDiff.c", "NativeStandardPath.c",
    "NativeStandardGlob.c", "NativeStandardData.c", "NativeStandardNetwork.c",
    "NativeStandardTimeCrypto.c", "NativeStandardSqlite.c", "NativeHosted.c", "NativeHostedWeb.c",
)


def runtime_source():
    parts = [f"#define ARCTICC_ENABLE_{feature} 1\n" for feature in FEATURES]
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
    if args.verify:
        if (not all((out / name).is_file() for name in (*names, manifest)) or
                (out / manifest).read_bytes() != host_manifest(out, names, runtime_source())):
            raise RuntimeError(f"Missing or stale {args.verify} runtime. On {args.verify} run "
                               "python -B compiler/hosted/build.py --out <bootstrap directory>")
        return

    compiler = args.compiler.resolve() if args.compiler else out / ("arcticc" + SUFFIX)
    if not args.host_only and not compiler.is_file():
        raise RuntimeError(f"Missing {compiler}. First run compiler/bootstrap/build.py --out {out} "
                           "or pass --compiler PATH to a standalone compiler.")
    gcc = shutil.which(args.gcc)
    if not gcc:
        raise RuntimeError("GCC is required to build the runtime. Specify its executable with --gcc.")
    env = os.environ.copy()
    env["PATH"] = str(Path(gcc).resolve().parent) + os.pathsep + env.get("PATH", "")
    flags = ["-static", "-municode", "-Wl,--no-insert-timestamp"] if WINDOWS else ["-pthread"]
    libraries = ["-lws2_32", "-lwinhttp", "-lbcrypt"] if WINDOWS else ["-lcurl", "-lcrypto"]
    out.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=out) as tmp:
        work = Path(tmp)
        if not args.host_only:
            lower = work / ("lower" + SUFFIX)
            subprocess.run([compiler, HERE / "lower.arcticc", "-o", lower], check=True)
        source = work / "host.c"
        source.write_bytes(runtime_source())
        command = [gcc, "-std=c11", "-m64", "-O2", "-s", "-DARCTICC_HOSTED=1", *flags]
        for name in names:
            full = name != "host-basic"
            features = ["-DARCTICC_ENABLE_HTTP=1", "-DARCTICC_ENABLE_CRYPTO=1"] if full else []
            subprocess.run([*command, *features, source, "-o", work / name, "-lm", *([] if windows else ["-ldl"]),
                            *(libraries if full else [])], env=env, check=True)
        (work / manifest).write_bytes(host_manifest(work, names, source.read_bytes()))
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
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--host-only", action="store_true", help="rebuild only the runtime")
    mode.add_argument("--verify", choices=["windows", "linux"], help="verify a prebuilt runtime for release")
    args = parser.parse_args()
    if not args.verify and (sys.platform not in ("linux", "win32") or
                            platform.machine().lower() not in ("x86_64", "amd64")):
        parser.error("build hosted assets on Windows or Linux x86-64")
    try:
        build(args)
    except (OSError, RuntimeError, subprocess.CalledProcessError) as exc:
        parser.exit(1, f"{exc}\n")


if __name__ == "__main__":
    main()
