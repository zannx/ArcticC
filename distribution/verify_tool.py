"""Install and run a trusted ArcticC tool package in a throwaway local directory."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import zipfile

from prepare import current_version, validate_tool


def verify(package, version, native):
    with zipfile.ZipFile(package) as archive:
        validate_tool(archive, version)

    with tempfile.TemporaryDirectory(prefix="arcticc-distribution-") as root:
        tmp = Path(root)
        feed = tmp / "feed"
        feed.mkdir()
        shutil.copyfile(package, feed / package.name)
        env = os.environ.copy()
        env.update(DOTNET_CLI_HOME=str(tmp / "dotnet-home"), NUGET_PACKAGES=str(tmp / "packages"),
                   DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")
        tools = tmp / "tools"
        cli = tools / ("arcticc.exe" if os.name == "nt" else "arcticc")
        subprocess.run(["dotnet", "tool", "install", "ArcticC", "--version", version,
                        "--tool-path", tools, "--source", feed, "--no-http-cache"],
                       env=env, cwd=tmp, timeout=120, check=True)
        (tmp / "sum.arcticc").write_text("print(20 + 22);\n", encoding="utf-8")

        def check(expected, *command):
            output = subprocess.check_output(command, cwd=tmp, env=env, timeout=45).decode().strip()
            if output != expected:
                raise ValueError(f"{command} returned {output!r}, expected {expected!r}")

        check("ArcticC " + version, cli, "--version")
        check("42", cli, "run", "sum.arcticc")
        if native:
            check("ArcticC " + version, cli, "selfhost", "--version")
            output = tmp / ("sum.exe" if os.name == "nt" else "sum")
            subprocess.run([cli, "compile", "sum.arcticc", "--backend", "aot", "-o", output],
                           cwd=tmp, env=env, timeout=60, check=True)
            check("42", output)
    print(f"Verified the local ArcticC {version} tool installation and removed the temporary tool.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--package", required=True, type=Path)
    parser.add_argument("--version", default=current_version())
    parser.add_argument("--native", action="store_true", help="also test embedded Windows or Linux x64 tools")
    args = parser.parse_args()
    verify(args.package.resolve(), args.version, args.native)


if __name__ == "__main__":
    main()
