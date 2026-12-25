"""Run the native suites against a completed host bootstrap."""
import argparse
from pathlib import Path
import subprocess
import sys

HERE = Path(__file__).resolve().parent


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("out", type=Path)
    folder = parser.parse_args().out.resolve(strict=True)
    compiler = folder / ("arcticc2.exe" if sys.platform == "win32" else "arcticc2")
    for suite in ("native", "modules", "decimals", "arguments", "selection"):
        subprocess.run([sys.executable, "-B", HERE / f"{suite}.py",
                        compiler if suite == "modules" else folder], check=True)


if __name__ == "__main__":
    main()
