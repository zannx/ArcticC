# SPDX-License-Identifier: MIT
"""Review Relay Cup round 150 answer files locally. Does not read GitHub or run submissions."""

import argparse
import json
from pathlib import Path
import re
import stat
import tempfile

if __package__:
    from . import score
else:
    import score

ROUND = 150
ROSTER = Path(__file__).with_name("relay-cup.json")
MAX_ENTRIES = 999


def read_file(path, limit):
    info = path.lstat()
    if (not stat.S_ISREG(info.st_mode) or info.st_size > limit or
            getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT):
        raise ValueError(f"Expected an ordinary file up to {limit} bytes at {path}")
    return path.read_bytes()


def parse(raw, field):
    try:
        data = json.loads(raw.decode("utf-8-sig"), object_pairs_hook=score.unique)
    except RecursionError as exc:
        raise ValueError("JSON nesting too deep") from exc
    if (not isinstance(data, dict) or set(data) != {"round", field} or
            type(data["round"]) is not int or data["round"] != ROUND):
        raise ValueError(f"Expected round {ROUND} and {field} only")
    return data


def encode(data):
    return (json.dumps(data, indent=2) + "\n").encode("utf-8")


def standings(entries):
    """Rank the reviewed answers using the same scorer as the offline kit."""
    if not isinstance(entries, list) or len(entries) > MAX_ENTRIES:
        raise ValueError(f"Expected a list of at most {MAX_ENTRIES} entries")
    if not entries:
        return []
    teams, issues = set(), set()
    for entry in entries:
        if not isinstance(entry, dict) or set(entry) != {"team", "issue", "answers"}:
            raise ValueError("Expected team, issue and answers only")
        team, issue = entry["team"], entry["issue"]
        if not isinstance(team, str) or not re.fullmatch(r"[a-zA-Z][a-zA-Z0-9_-]{2,23}", team):
            raise ValueError("Team aliases need 3–24 ASCII letters, digits, '_' or '-', starting with a letter")
        if type(issue) is not int or not 1 <= issue <= 999999999:
            raise ValueError("Use a positive GitHub issue number up to nine digits")
        if team.lower() in teams or issue in issues:
            raise ValueError("Duplicate team alias or issue number")
        teams.add(team.lower())
        issues.add(issue)

    # Map issue order to anonymous team numbers so tied ranks stay reproducible
    # regardless of review order. Paths never contain user-supplied names.
    ordered = sorted(entries, key=lambda row: row["issue"])
    with tempfile.TemporaryDirectory(prefix="arcticc-cup-") as work:
        folder = Path(work)
        for number, row in enumerate(ordered, 1):
            payload = {"round": ROUND, "answers": row["answers"]}
            (folder / f"team-{number}.json").write_bytes(json.dumps(payload).encode("utf-8"))
        scores = score.standings(folder, ROUND)
    return [{"rank": rank, "team": ordered[number - 1]["team"], "issue": ordered[number - 1]["issue"],
             "ascent": ascent, "uptime": uptime, "battery": battery, "total": total}
            for rank, number, ascent, uptime, battery, total in scores]


def leaderboard(roster=ROSTER):
    data = parse(read_file(roster, 1024 * 1024), "entries")
    return {"round": ROUND, "leaders": standings(data["entries"])}


def build_cup(output, roster=ROSTER):
    board = leaderboard(roster)
    files = {
        f"round-{ROUND}.json": {"round": ROUND, "tasks": score.inputs(ROUND)},
        "relay-cup.json": board,
    }
    output.mkdir(parents=True, exist_ok=True)
    for name in files:
        if (output / name).exists() or (output / name).is_symlink():
            raise ValueError(f"Choose a fresh output directory. {name} already exists.")
    for name, data in files.items():
        with (output / name).open("xb") as file:
            file.write(encode(data))


def review(path, team, issue, *, roster=ROSTER, add=False):
    """Recompute the proposed rank. Only an explicit add edits the local roster."""
    original = read_file(roster, 1024 * 1024)
    data = parse(original, "entries")
    entry = parse(read_file(path, 4096), "answers")
    if not isinstance(data["entries"], list):
        raise ValueError("Expected a list of entries")
    data["entries"].append({"team": team, "issue": issue, "answers": entry["answers"]})
    leaders = standings(data["entries"])
    if add:
        data["entries"].sort(key=lambda row: row["issue"])
        # Keep a complete previous file if validation or writing fails.
        with tempfile.TemporaryDirectory(dir=roster.parent, prefix=".cup-") as work:
            pending = Path(work) / "roster.json"
            pending.write_bytes(encode(data))
            if read_file(roster, 1024 * 1024) != original:
                raise ValueError("Roster changed during review. Preview the result again.")
            pending.replace(roster)
    return next(row for row in leaders if row["issue"] == issue)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--roster", type=Path, default=ROSTER, help="Local reviewed JSON file")
    commands = parser.add_subparsers(dest="action", required=True)
    commands.add_parser("check", help="Validate the reviewed roster and print standings")
    commands.add_parser("build", help="Generate the public case and ranking files").add_argument("output", type=Path)
    for name, help_text in (("preview", "Score an entry without saving it"), ("add", "Add one reviewed result locally")):
        command = commands.add_parser(name, help=help_text)
        command.add_argument("answers", type=Path)
        command.add_argument("--team", required=True, help="Public team alias")
        command.add_argument("--issue", required=True, type=int, help="Reviewed issue number")
    args = parser.parse_args()
    try:
        if args.action == "build":
            build_cup(args.output, args.roster)
        elif args.action == "check":
            print(json.dumps(leaderboard(args.roster), indent=2))
        else:
            row = review(args.answers, args.team, args.issue, roster=args.roster, add=args.action == "add")
            print(json.dumps(row, indent=2))
    except (OSError, ValueError, RecursionError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    main()
