# SPDX-License-Identifier: MIT
"""Run the same input/output examples as ArcticC Academy in your own repository."""

import argparse
import json
from pathlib import Path
import subprocess


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--arcticc", default="arcticc", help="CLI executable or ArcticC.dll")
    cli = parser.parse_args().arcticc
    command = ["dotnet", str(Path(cli).resolve())] if cli.endswith(".dll") else [cli]
    folder = Path(__file__).resolve().parent
    cases = json.loads((folder / "cases.json").read_bytes())
    subprocess.run([*command, "check", "--strict", "main.arcticc"], cwd=folder, check=True, timeout=20)
    matched = 0
    for case in cases:
        result = subprocess.run([*command, "run", "main.arcticc"], cwd=folder, capture_output=True,
                                input=case["input"], encoding="utf-8", timeout=10)
        if result.returncode or result.stderr or result.stdout != case["output"]:
            print("Input", case["input"], "expected", repr(case["output"]),
                  "received", repr((result.stderr or result.stdout)[:200]))
        else:
            matched += 1
    print(f"{matched}/{len(cases)}")
    return 0 if matched == len(cases) and cases else 1


if __name__ == "__main__":
    raise SystemExit(main())
