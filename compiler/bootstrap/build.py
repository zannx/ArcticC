#!/usr/bin/env python3
"""Bootstrap the ArcticC compiler on Linux or Windows x86-64."""
import argparse
import hashlib
import platform
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

COMPILER = Path(__file__).resolve().parents[1]
WINDOWS = sys.platform == "win32"
SUFFIX = ".exe" if WINDOWS else ""


def source_bytes(windows=False) -> bytes:
    manifest = COMPILER / ("windows-x64.txt" if windows else "linux-x64.txt")
    files = manifest.read_text(encoding="ascii").splitlines()
    return b"".join((COMPILER / name).read_text(encoding="utf-8-sig").encode("utf-8") + b"\n"
                    for name in files if name)


def run(command, data=b""):
    result = subprocess.run(command, input=data, capture_output=True, timeout=180)
    if result.returncode:
        # Seed diagnostics may be on stdout. Never dump a whole image on error.
        error = (result.stderr or result.stdout)[:2000].decode("utf-8", "replace")
        raise RuntimeError(f"{command[0]} exited with {result.returncode}\n{error}")
    return result.stdout


def bootstrap_16(args, source, work):
    seed = work / "seed.arcticc"
    seed.write_bytes((COMPILER / "bootstrap/host.arcticc").read_bytes() + b"\n" + source)
    cli = [args.arcticc]
    if args.arcticc.lower().endswith(".dll"):
        cli = ["dotnet", str(Path(args.arcticc).resolve())]
    print("Checking the seed with ArcticC 1.6", flush=True)
    run(cli + ["check", "--strict", seed])
    executable = work / ("seed" + SUFFIX)
    run(cli + ["compile", seed, "-o", executable, "--gcc", args.gcc])
    # ArcticC 1.6 has a text-only output channel. The seed emits hex.
    result = run([executable], source)
    try:
        return bytes.fromhex(result.decode("ascii"))
    except ValueError as exc:
        raise RuntimeError(f"invalid seed output {result[:160]!r}") from exc


def build(args):
    source = source_bytes(WINDOWS)
    out = args.out.resolve()
    out.mkdir(parents=True, exist_ok=True)
    if any(out.iterdir()):
        raise RuntimeError(f"choose an empty output directory, {out} is in use")
    with tempfile.TemporaryDirectory(prefix="arcticc2-") as tmp:
        work = Path(tmp)
        if args.from_compiler:
            # The previous compiler can use a different backend or optimizer.
            # Build the new seed with it before comparing successive outputs.
            seed = work / ("seed" + SUFFIX)
            seed.write_bytes(run([args.from_compiler.resolve()], source))
            seed.chmod(0o755)
            image = run([seed], source)
        else:
            image = bootstrap_16(args, source, work)
        if not image.startswith(b"MZ" if WINDOWS else b"\x7fELF\x02\x01"):
            raise RuntimeError("expected an executable for this host")
        files = []
        checksums = []
        for name in ("stage1", "stage2", "arcticc2"):
            compiler = work / (name + SUFFIX)
            compiler.write_bytes(image)
            compiler.chmod(0o755)
            files.append(compiler)
            checksums.append(f"{hashlib.sha256(image).hexdigest()}  {compiler.name}")
            print(checksums[-1], flush=True)
            next_image = run([compiler], source)
            if next_image != image:
                raise RuntimeError(f"{name} did not reproduce its own binary")
            image = next_image
        # A compiler built here runs on this host. Its source determines
        # which platform it will in turn emit programs for.
        target = "linux-x64" if WINDOWS else "windows-x64"
        cross = work / ("arcticc2-" + target + SUFFIX)
        cross.write_bytes(run([compiler], source_bytes(not WINDOWS)))
        cross.chmod(0o755)
        files.append(cross)
        checksums.append(f"{hashlib.sha256(cross.read_bytes()).hexdigest()}  {cross.name}")
        (out / "compiler.arcticc").write_bytes(source)
        (out / "SHA256SUMS").write_bytes(("\n".join(checksums) + "\n").encode("ascii"))
        for file in files:
            shutil.copy(file, out)
    print(f"Self-hosting verified, {len(source)} source bytes, {len(image)} executable bytes")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    start = parser.add_mutually_exclusive_group()
    start.add_argument("--arcticc", default="arcticc", help="1.6 CLI or ArcticC.dll")
    start.add_argument("--from-compiler", type=Path, help="existing native ArcticC 2 compiler")
    parser.add_argument("--gcc", default=shutil.which("gcc") or "gcc", help="GCC for the 1.6 seed")
    parser.add_argument("--out", type=Path, required=True, help="empty output directory")
    args = parser.parse_args()
    if sys.platform not in ("linux", "win32") or platform.machine().lower() not in ("x86_64", "amd64"):
        parser.error("run this build on Linux or Windows x86-64")
    try:
        build(args)
    except (RuntimeError, OSError, subprocess.TimeoutExpired) as exc:
        parser.exit(1, f"{exc}\n")


if __name__ == "__main__":
    main()
