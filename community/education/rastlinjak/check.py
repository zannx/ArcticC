# SPDX-License-Identifier: MIT
"""Preveri eno nalogo ali vse naloge z omejenim izvajanjem."""
from pathlib import Path
import argparse
import json
import subprocess
import sys


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("lesson", nargs="?", type=int, choices=range(1, 7))
    parser.add_argument("--arcticc", default="arcticc", help="arcticc.exe ali ArcticC.dll")
    options = parser.parse_args()
    tool = options.arcticc
    cmd = ["dotnet", str(Path(tool).resolve())] if tool.lower().endswith(".dll") else [tool]
    folder = Path(__file__).resolve().parent
    cases = json.loads((folder / "cases.json").read_bytes())
    passed = count = 0
    for lesson in ([options.lesson] if options.lesson else range(1, 7)):
        source = folder / f"ura{lesson}.arcticc"
        for values, expected in cases[str(lesson)]:
            count += 1
            try:
                result = subprocess.run([*cmd, "run", "--safe", str(source)], capture_output=True,
                                        input=json.dumps(values) + "\n", encoding="utf-8", timeout=12)
            except (OSError, subprocess.TimeoutExpired) as error:
                print(f"Preveri namestitev in zagon ArcticC 2.2.1. {error}", file=sys.stderr)
                return 2
            if result.returncode or result.stdout.strip() != str(expected):
                print(f"Ura {lesson}, vhod {values}, pričakovano {expected}, prejeto "
                      f"{(result.stderr or result.stdout)[:200]!r}")
            else:
                passed += 1
    print(f"Uspešni preizkusi {passed}/{count}")
    return 0 if passed == count and count else 1


if __name__ == "__main__":
    sys.exit(main())
