"""Verify the released bytes and generate WinGet and Homebrew submissions offline."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET
import zipfile


ROOT = Path(__file__).resolve().parents[1]
PACKAGE_ID = "zannx.ArcticC"


def current_version():
    return ET.parse(ROOT / "ArcticC/ArcticC.csproj").findtext(".//Version")


def checked_assets(assets, version):
    """The release checksums bind both generated installers to the same build."""
    if not version or not re.fullmatch(r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}", version):
        raise ValueError("Expected a stable major.minor.patch version")
    sums = {}
    for line in (assets / "SHA256SUMS").read_text(encoding="ascii").splitlines():
        match = re.fullmatch(r"([a-fA-F0-9]{64})  ([a-zA-Z0-9][a-zA-Z0-9_.-]*)", line)
        if not match or match[2].lower() in sums:
            raise ValueError("Malformed or duplicate SHA256SUMS entry")
        sums[match[2].lower()] = match[1].lower()
    win = assets / f"ArcticC-{version}-win-x64.zip"
    tool = assets / f"ArcticC.{version}.nupkg"
    for file in (win, tool):
        digest = hashlib.sha256(file.read_bytes()).hexdigest()
        if sums.get(file.name.lower()) != digest:
            raise ValueError(f"Missing or mismatched SHA-256 for {file.name}")
    return win, tool, sums[win.name.lower()], sums[tool.name.lower()]


def check_entries(archive, required):
    names = archive.namelist()
    if len(set(names)) != len(names) or not set(required).issubset(names):
        raise ValueError("Missing or duplicate entries in " + archive.filename)
    if archive.testzip() is not None:
        raise ValueError("Damaged archive " + archive.filename)


def validate_tool(archive, version):
    folder = "tools/net10.0/any/"
    check_entries(archive, ["ArcticC.nuspec", "README.md", "LICENSE", "LICENSING.md",
                            folder + "ArcticC.dll", folder + "ArcticC.deps.json",
                            folder + "ArcticC.runtimeconfig.json", folder + "DotnetToolSettings.xml"])
    metadata = ET.fromstring(archive.read("ArcticC.nuspec")).find("{*}metadata")
    if (metadata is None or metadata.findtext("{*}id") != "ArcticC"
            or metadata.findtext("{*}version") != version
            or metadata.find("{*}packageTypes/{*}packageType[@name='DotnetTool']") is None
            or metadata.findtext("{*}license[@type='file']") != "LICENSING.md"
            or metadata.findtext("{*}readme") != "README.md"):
        raise ValueError("Expected the ArcticC .NET tool for " + version)
    settings = ET.fromstring(archive.read(folder + "DotnetToolSettings.xml"))
    command = settings.find("./Commands/Command")
    if command is None or command.attrib != dict(Name="arcticc", EntryPoint="ArcticC.dll", Runner="dotnet"):
        raise ValueError("Unexpected CLI entry point")


def prepare(assets, out, version):
    win, tool, win_hash, tool_hash = checked_assets(assets, version)
    with zipfile.ZipFile(win) as archive:
        check_entries(archive, [win.stem + "/" + name for name in (
            "arcticc.exe", "ArcticC.Ide.exe", "ArcticC.dll", "ArcticC.Ide.dll", "ArcticC.runtimeconfig.json",
            "ArcticC.Ide.runtimeconfig.json", "LICENSE", "LICENSING.md")])
    with zipfile.ZipFile(tool) as archive:
        validate_tool(archive, version)

    dest = out / "winget-pkgs/manifests/z/zannx/ArcticC" / version
    formula = out / "homebrew-arcticc/Formula/arcticc.rb"
    out.mkdir(parents=True, exist_ok=False)
    dest.mkdir(parents=True)
    formula.parent.mkdir(parents=True)
    files = [dest / (PACKAGE_ID + suffix) for suffix in (".yaml", ".installer.yaml", ".locale.en-US.yaml")]
    for path in [*files, formula]:
        template = Path(__file__).parent / "templates" / (path.name + ".in")
        contents = template.read_text(encoding="utf-8").replace("@VERSION@", version)
        contents = contents.replace("@WIN_SHA256@", win_hash.upper()).replace("@TOOL_SHA256@", tool_hash)
        path.write_text(contents, encoding="utf-8", newline="\n")
    data = {"version": version, "tool": tool.name, "tool_sha256": tool_hash,
            "winget": dest.relative_to(out).as_posix(), "formula": formula.relative_to(out).as_posix()}
    (out / "distribution.json").write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")
    return data


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--assets", required=True, type=Path, help="directory with SHA256SUMS, Windows ZIP and NuGet tool")
    parser.add_argument("--out", required=True, type=Path, help="new directory outside the release assets")
    parser.add_argument("--version", default=current_version(), help="defaults to the current CLI version")
    args = parser.parse_args()
    try:
        data = prepare(args.assets.resolve(), args.out.resolve(), args.version)
    except (OSError, ValueError, zipfile.BadZipFile, ET.ParseError) as error:
        parser.error(str(error))
    print("WinGet:", args.out / data["winget"])
    print("Homebrew:", args.out / data["formula"])
    print("NuGet:", data["tool"], data["tool_sha256"])


if __name__ == "__main__":
    main()
