"""Build the real ArcticC OS terminal with an in-guest ArcticC application compiler."""
import argparse
from pathlib import Path
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import zlib

import guest

HERE = Path(__file__).resolve().parent
DEMO = (b'func times(n,m) { local t=0; while(m>0){t=t+n;m=m-1;} return t; }\n'
        b'v = times(6,7);\nprint("answer "); print(v); print("\\n");\n'
        b'if(v>0){ print(-v); print("\\n"); print(v==42); print("\\n"); }')


def seed_disk(path, extras=()):
    # ArcticFS v2 stores a checksum in every catalog sector, even unused ones.
    image = bytearray(1024 * 1024)
    image[:8] = b"ARCTICFS"
    struct.pack_into("<I", image, 8, 2)
    files = [(b"/good", DEMO), *extras]
    for slot in range(1, 65):
        offset = slot * 512
        if slot <= len(files):
            name, source = files[slot - 1]
            if len(name) > 64 or len(source) > 432:
                raise ValueError("ArcticFS record too large")
            struct.pack_into("<BBH", image, offset, 2, len(name), len(source))
            image[offset + 16:offset + 16 + len(name)] = name
            image[offset + 80:offset + 80 + len(source)] = source
        struct.pack_into("<I", image, offset + 12, zlib.crc32(image[offset:offset + 512]))
    with path.open("xb") as target:
        target.write(image)


def replace(path, before, after):
    text = path.read_text(encoding="utf-8")
    if text.count(before) != 1:
        raise ValueError(f"unknown integration point {before!r} in {path.name}")
    path.write_text(text.replace(before, after), encoding="utf-8")


def stage_tools(work, tools):
    # Stage local sources and compiler resources. A normal image without this
    # option retains the stock terminal and never references the new hooks.
    if not (tools / "ArcticC/ArcticC.csproj").is_file():
        raise ValueError("Initialize the ArcticC OS toolchain/ArcticC submodule first.")
    for name in ("ArcticC", "Lib", "Examples/freestanding-os", "LICENSES"):
        shutil.copytree(tools / name, work / name, ignore=shutil.ignore_patterns("obj", "bin", "build"))
    for name in ("LICENSE", "global.json", "LICENSING.md", "README.md"):
        shutil.copyfile(tools / name, work / name)
    compiler = work / "ArcticC/Compiler"
    shell = compiler / "FreestandingCommandShell.s"
    hook = "    cmd_extension boot_terminal_execute_files"
    replace(shell, hook, "    cmd_extension cc2_terminal\n" + hook)
    with shell.open("a", encoding="utf-8") as f:
        f.write("\n" + (HERE / "desktop.s").read_text(encoding="utf-8"))
    emitter = compiler / "FreestandingEmitter.cs"
    marker = '            Line(function.Label + ":");'
    # Named aliases keep the extension independent of function declaration order.
    labels = ['            if (!isUserProgram && desktop is not null)', '            {']
    for name in ("cc2Entry", "cc2Worker"):
        labels.append(f'                if (function.Declaration.Name == "{name}") Line("{name}:");')
    for name in ("cc2Try", "cc2Abort", "cc2Read", "cc2Write", "cc2Mode"):
        labels.append(f'                if (function.Declaration.Name == "{name}") Line("    jmp {name}");')
    labels.append("            }")
    replace(emitter, marker, marker + "\n" + "\n".join(labels))
    dll = work / "cli/ArcticC.dll"
    subprocess.run(["dotnet", "build", "ArcticC/ArcticC.csproj", "-c", "Release", "-o",
                    "cli", "--nologo", "--verbosity", "quiet"], cwd=work, check=True, timeout=180)
    return dll


def desktop_source():
    # Build just the shared front end, verifier, byte emission helpers and
    # desktop-specific 32-bit target. No host paths or command line handling.
    manifest = (HERE.parent / "linux-x64.txt").read_text(encoding="utf-8").splitlines()
    modules = [HERE.parent / name for name in manifest[:manifest.index("x64.arcticc")]]
    text = "\n".join(path.read_text(encoding="utf-8") for path in modules)
    strings = (HERE.parent / "strings.arcticc").read_text(encoding="utf-8")
    text += "\n" + strings[:strings.index("func strConvert(")]
    helpers = (HERE.parent / "x64.arcticc").read_text(encoding="utf-8")
    text += "\n" + helpers[:helpers.index("func cgFrame(")]
    text += "\n" + (HERE / "acapp.arcticc").read_text(encoding="utf-8")
    # Keep one set of globals. Every command creates a new arena and runs
    # all initializers again. The OS may invoke the compiler repeatedly.
    text = re.sub(r"°[^°]*°", "", text)
    initializers = re.findall(r"^([a-zA-Z]\w*) = ([^;\n]+);", text, re.MULTILINE)
    definitions = re.sub(r"^([a-zA-Z]\w*) = [^;\n]+;", r"\1 = 0;", text, flags=re.MULTILINE)
    setup = "\n".join(f"{name} = {value};" for name, value in initializers)
    unit = (definitions + '\nfunc cc2Worker() {\nif(guestBuffer == null){return panic("out of memory",0);}\n'
            'guestFillLiterals();\n' + setup + "\nreturn ccCompile();\n}\n")
    adapted = guest.lower(unit)
    glue = (HERE / "desktop.arcticc").read_text(encoding="utf-8")
    start = adapted.index("func panic(")
    alloc = adapted.index("func guestAlloc(")
    end = adapted.index("func guestDigit(")
    runtime = (HERE / "runtime.arcticc").read_text(encoding="utf-8")
    source = adapted[:start] + glue + "\n" + adapted[alloc:end] + adapted[len(runtime):]
    # OS 0.1.5 infers local storage for assignments inside functions.
    return re.sub(r'("(?:\\.|[^"\\])*")|\blocal\s+(?=\w+\s*=)', lambda m: m[1] or "", source)


def build(project, output, gcc):
    if output.exists():
        raise ValueError("choose a new path for the desktop image")
    with tempfile.TemporaryDirectory(prefix="arcticc-desktop-") as directory:
        work = Path(directory)
        dll = stage_tools(work, project / "toolchain/ArcticC")
        staged = work / "desktop"
        for name in ("src", "ui"):
            shutil.copytree(project / name, staged / name)
        shutil.copyfile(project / "arcticc.json", staged / "arcticc.json")
        with (staged / "src/main.arcticc").open("a", encoding="utf-8") as source:
            source.write("\n" + desktop_source())
        image = work / "desktop.bin"
        subprocess.run(["dotnet", dll, "image", staged, "--format", "bin",
                        "--keyboard", "sl", "--gcc", gcc, "-o", image], check=True, timeout=180)
        with output.open("xb") as target:
            target.write(image.read_bytes())
        print(f"Desktop image {output} ({output.stat().st_size} bytes)")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--project", required=True, type=Path, help="ArcticC OS source tree")
    parser.add_argument("--output", required=True, type=Path, help="new Multiboot image")
    parser.add_argument("--demo-disk", type=Path, help="new ArcticFS v2 virtual disk containing /good")
    parser.add_argument("--gcc", default=shutil.which("gcc") or "gcc")
    args = parser.parse_args()
    try:
        if args.demo_disk and (args.demo_disk.exists() or args.demo_disk.resolve() == args.output.resolve()):
            raise ValueError("choose a separate new file for the demo disk")
        build(args.project.resolve(), args.output.resolve(), args.gcc)
        if args.demo_disk:
            seed_disk(args.demo_disk)
            print(f"ArcticFS demo disk {args.demo_disk}")
    except (OSError, ValueError, subprocess.SubprocessError) as exc:
        sys.exit(str(exc))
