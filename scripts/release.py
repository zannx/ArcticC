"""Build local distributions on Windows from a committed tree and verified native builds."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tarfile
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]


def run(root, *args):
    print("+", *args, flush=True)
    subprocess.run(args, cwd=root, check=True)


def check_images(folder, source, windows):
    name = "windows" if windows else "linux"
    ext = ".exe" if windows else ""
    manifest = source / f"compiler/{name}-x64.txt"
    combined = b"".join((manifest.parent / f).read_text(encoding="utf-8-sig").encode() + b"\n"
                        for f in manifest.read_text(encoding="ascii").splitlines() if f)
    path = folder / ("arcticc" + ext)
    data = path.read_bytes()
    if not data or any((folder / (stage + ext)).read_bytes() != data for stage in ("stage1", "stage2")):
        raise ValueError(f"{name} bootstrap mismatch")
    if combined != (folder / "compiler.arcticc").read_bytes():
        raise ValueError(f"Rebuild {name} with the committed sources")
    return path


def archive(folder, assets, windows):
    paths = sorted(p for p in folder.rglob("*") if p.is_file())
    if windows:
        with zipfile.ZipFile(assets / (folder.name + ".zip"), "x", zipfile.ZIP_DEFLATED) as z:
            for path in paths:
                name = path.relative_to(folder)
                if name.as_posix() == "ArcticC.exe":
                    name = Path("arcticc.exe")
                z.write(path, folder.name + "/" + name.as_posix())
        return
    with tarfile.open(assets / (folder.name + ".tar.gz"), "x:gz") as tar:
        for path in paths:
            name = path.relative_to(folder)
            if name.as_posix() == "ArcticC":
                name = Path("arcticc")
            info = tar.gettarinfo(str(path), arcname=f"{folder.name}/{name.as_posix()}")
            executable = name.as_posix() in ("arcticc", "native/arcticc", "native/arcticc-windows-x64")
            info.mode = 0o755 if executable else 0o644
            with path.open("rb") as f:
                tar.addfile(info, f)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--windows", type=Path, required=True, help="Windows bootstrap directory")
    parser.add_argument("--linux", type=Path, required=True, help="Linux bootstrap directory")
    parser.add_argument("--out", type=Path, required=True, help="new directory")
    args = parser.parse_args()
    if sys.platform != "win32":
        parser.error("Build the Windows IDE and combined release on Windows")
    out = args.out.resolve()
    out.mkdir(parents=True)
    assets = out / "assets"
    assets.mkdir()
    src = out / "source"
    run(ROOT, "git", "archive", "--format=zip", "-o", out / "source.zip", "HEAD")
    with zipfile.ZipFile(out / "source.zip") as z:
        z.extractall(src)
    version = ET.parse(src / "ArcticC/ArcticC.csproj").findtext(".//Version")
    if not version or ET.parse(src / "ArcticC.Ide/ArcticC.Ide.csproj").findtext(".//Version") != version:
        raise ValueError("CLI and IDE versions must agree")
    release = "ArcticC-" + version
    sources = assets / (release + "-source.zip")
    (out / "source.zip").rename(sources)
    native = out / "native"
    native.mkdir()
    win = check_images(args.windows.resolve(), src, True)
    linux = check_images(args.linux.resolve(), src, False)
    for path in (win, linux):
        shutil.copyfile(path, native / path.name)
    if subprocess.check_output([win, "--version"]).decode().strip() != "ArcticC " + version:
        raise ValueError("Compiler and CLI versions must agree")
    cross = win.parent / "arcticc-linux-x64.exe"
    for cc, target, reference in ((win, "windows", win), (cross, "linux", linux)):
        test = out / ("rebuilt-" + target)
        run(src, cc, "--sources", f"compiler/{target}-x64.txt", "-o", test)
        if test.read_bytes() != reference.read_bytes():
            raise ValueError(f"Rebuilding {target} with the Windows package failed")

    props = ["-c", "Release", f"-p:ArcticCNativeDirectory={native}", "-p:DebugType=None"]
    run(src, "dotnet", "pack", "ArcticC/ArcticC.csproj", *props, "--artifacts-path", out / "pack", "-o", assets)
    run(src, sys.executable, "-B", "playground/build.py", "--output", out / "web")
    run(src, sys.executable, "-B", "playground/tests/check_downloads.py", "--site", out / "web")
    kit = assets / "browser-kit.zip"
    shutil.copyfile(out / "web/browser-kit.zip", kit)
    editor = src / "editors/vscode"
    meta = json.loads((editor / "package.json").read_text(encoding="utf-8"))
    run(editor, "npm.cmd", "run", "package")
    vsix = assets / f"{meta['name']}-{meta['version']}.vsix"
    shutil.copyfile(src / "artifacts" / ("ArcticC-" + meta["version"]) / vsix.name, vsix)
    for rid, project, compiler, other in (
            ("win-x64", "ArcticC.Ide", win, cross),
            ("linux-x64", "ArcticC", linux, linux.parent / "arcticc-windows-x64")):
        dest = out / f"{release}-{rid}"
        run(src, "dotnet", "publish", f"{project}/{project}.csproj", *props, "-r", rid,
            "--self-contained", "false", "--artifacts-path", out / ("build-" + rid), "-o", dest)
        for directory in ("compiler", "Lib", "Examples", "docs", "community"):
            shutil.copytree(src / directory, dest / directory,
                            ignore=shutil.ignore_patterns("bin", "obj", "__pycache__", "node_modules", "artifacts"))
        (dest / "native").mkdir(exist_ok=True)
        for file in (compiler, other):
            shutil.copyfile(file, dest / "native" / file.name)
        for file in (src / "README.md", sources, vsix, kit):
            shutil.copyfile(file, dest / file.name)
        if rid == "win-x64":
            cli = dest / "ArcticC.exe"
            hello = out / "hello.exe"
            direct = out / "hello-native.exe"
            run(dest, cli, "compile", "Examples/hello.arcticc", "-o", hello)
            run(dest, dest / "native/arcticc.exe", "Examples/hello.arcticc", "-o", direct)
            if hello.read_bytes() != direct.read_bytes() or subprocess.check_output([hello]).strip() != b"Hello, world!":
                raise ValueError("The packaged CLI failed the default self-hosted build test")
            run(dest, cli, "selfhost", "--check", "compiler/examples/report.arcticc")
        archive(dest, assets, rid == "win-x64")
    hashes = [f"{hashlib.sha256(p.read_bytes()).hexdigest()}  {p.name}" for p in sorted(assets.iterdir())]
    (assets / "SHA256SUMS").write_bytes(("\n".join(hashes) + "\n").encode())
    print(assets, flush=True)


if __name__ == "__main__":
    main()
