# SPDX-License-Identifier: MIT
"""Team tool. Run only your own trusted ArcticC solutions on your own computer."""

import argparse
import json
from pathlib import Path
import re
import subprocess
import sys


def solve(command, task, cases):
    folder = Path(__file__).resolve().parent / task
    result = []
    for values in cases:
        try:
            run = subprocess.run([*command, "run", "main.arcticc"], cwd=folder, timeout=10,
                                 input=json.dumps(values), text=True, encoding="utf-8", capture_output=True)
            valid = not run.returncode and not run.stderr and re.fullmatch(r"[0-9]{1,8}/[0-9]{1,8}", run.stdout)
        except subprocess.TimeoutExpired:
            valid = False
        if not valid:
            print(f"{task} #{len(result) + 1} skipped. Run python check.py in {task}.", file=sys.stderr)
        result.append(run.stdout if valid else None)
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("inputs", type=Path, help="Round JSON from the organizer")
    parser.add_argument("team", type=int, help="Assigned team number from 1 to 999")
    parser.add_argument("--arcticc", default="arcticc", help="CLI executable or ArcticC.dll")
    args = parser.parse_args()
    if not 1 <= args.team <= 999:
        parser.error("Team must be between 1 and 999")
    cli = args.arcticc
    command = ["dotnet", str(Path(cli).resolve())] if cli.endswith(".dll") else [cli]
    output = Path(f"team-{args.team}.json")
    if output.exists():
        parser.error(f"Move {output} aside before submitting again")
    try:
        data = json.loads(args.inputs.read_bytes())
        tasks = data["tasks"]
        if (type(data["round"]) is not int or not 1 <= data["round"] <= 999999 or
                set(tasks) != {"ascent", "uptime", "battery"} or
                any(len(rows) != 4 or not isinstance(rows, list) or
                    any(not isinstance(row, list) or len(row) > 30 or
                        any(type(n) is not int or abs(n) > 200 for n in row) for row in rows)
                    for rows in tasks.values())):
            parser.error("Invalid round")
        answers = {task: solve(command, task, tasks[task]) for task in ("ascent", "uptime", "battery")}
        with output.open("x", encoding="utf-8", newline="\n") as out:
            json.dump({"round": data["round"], "answers": answers}, out, indent=2)
            out.write("\n")
        print(output)
    except (KeyError, TypeError, ValueError, OSError) as error:
        parser.error(f"Check the round file and CLI path. {error}")


if __name__ == "__main__":
    main()
