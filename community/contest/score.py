# SPDX-License-Identifier: MIT
"""Prepare ArcticC rounds and score anonymous JSON answers offline. Never execute submissions."""

import argparse
from itertools import accumulate, groupby
import json
from pathlib import Path
import random
import re
import stat


def inputs(number):
    # random() with an integer seed is reproducible across Python versions.
    rng = random.Random(number)
    heights, packets, changes = [], [], []
    for length in (4, 8, 15, 30):
        heights.append([int(rng.random() * 200) - 25 for _ in range(length)])
        packets.append([int(rng.random() * 1.8) for _ in range(length)])
        changes.append([int(rng.random() * 15) - 7 for _ in range(length)])
    return {"ascent": heights, "uptime": packets, "battery": changes}


def expected(task, values):
    if task == "ascent":
        diff = [b - a for a, b in zip(values, values[1:])]
        return f"{sum(x for x in diff if x > 0)}/{-sum(x for x in diff if x < 0)}"
    if task == "uptime":
        events = groupby(enumerate(values, 1), key=lambda item: item[1] == 0)
        longest = max((list(group) for silent, group in events if silent), key=len, default=[])
        return f"{longest[0][0]}/{len(longest)}" if longest else "0/0"
    if task == "battery":
        totals = list(accumulate(values, initial=0))
        return f"{-min(totals)}/{max(totals) - min(totals)}"
    raise ValueError("Unknown task")


def unique(pairs):
    if len(dict(pairs)) != len(pairs):
        raise ValueError("Duplicate JSON field")
    return dict(pairs)


def score(path, number, tasks):
    info = path.lstat()
    if (not stat.S_ISREG(info.st_mode) or info.st_size > 4096 or
            getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT):
        raise ValueError("Expected an ordinary file up to 4096 bytes")
    data = json.loads(path.read_bytes(), object_pairs_hook=unique)
    if (not isinstance(data, dict) or set(data) != {"round", "answers"} or
            type(data["round"]) is not int or data["round"] != number):
        raise ValueError("Invalid entry or wrong round")
    answers = data["answers"]
    if not isinstance(answers, dict) or answers.keys() != tasks.keys():
        raise ValueError("Expected all three tasks")
    points = []
    for task, cases in tasks.items():
        row = answers[task]
        if (not isinstance(row, list) or len(row) != len(cases) or
                any(a is not None and (not isinstance(a, str) or not re.fullmatch(r"[0-9]{1,8}/[0-9]{1,8}", a))
                    for a in row)):
            raise ValueError(f"Expected {len(cases)} answers in {task}, each a pair like 2/5 or null")
        points.append(sum(a == expected(task, v) for a, v in zip(row, cases)))
    return points


def standings(folder, number):
    tasks = inputs(number)
    scores = []
    for path in folder.iterdir():
        if not re.fullmatch(r"team-[1-9][0-9]{0,2}\.json", path.name):
            raise ValueError("Use a folder containing only team-1.json to team-999.json")
        team = int(path.stem[5:])
        try:
            row = score(path, number, tasks)
        except (ValueError, RecursionError) as error:
            raise ValueError(f"Invalid entry for team {team}: {error}") from error
        scores.append((sum(row), team, row))
    if not scores:
        raise ValueError("No entries to rank")
    previous = None
    result = []
    for index, (total, team, row) in enumerate(sorted(scores, key=lambda x: (-x[0], x[1])), 1):
        if previous != total:
            rank = index
        result.append((rank, team, *row, total))
        previous = total
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=("prepare", "rank"))
    parser.add_argument("round", type=int, help="Round number (1 to 999999)")
    parser.add_argument("entries", type=Path, nargs="?", help="Folder of team answers for rank")
    args = parser.parse_args()
    if not 1 <= args.round <= 999999 or (args.action == "rank") != bool(args.entries):
        parser.error("Use prepare 42 or rank 42 entries")
    try:
        if args.action == "prepare":
            name = f"round-{args.round}.json"
            with open(name, "x", encoding="utf-8", newline="\n") as out:
                json.dump({"round": args.round, "tasks": inputs(args.round)}, out)
                out.write("\n")
            print(name)
        else:
            rows = standings(args.entries, args.round)
            print("Rank  Team  Ascent  Uptime  Battery  Total/12")
            for rank, team, ascent, uptime, battery, total in rows:
                print(f"{rank:4}  {team:4}  {ascent:6}  {uptime:6}  {battery:7}  {total:8}")
    except (OSError, ValueError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    main()
