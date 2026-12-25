# SPDX-License-Identifier: MIT
"""Build standalone bilingual challenge projects and the offline instructor pack."""

import argparse
import json
from pathlib import Path
import subprocess
import sys
import tempfile
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

from showcase import starter_files

HERE = Path(__file__).resolve().parent
TASKS = HERE / "challenges"
IDS = ("ascent", "uptime", "battery")
LANGUAGES = ("en", "sl")


def load_tasks():
    tasks = []
    for key in IDS:
        item = json.loads((TASKS / key / "task.json").read_bytes())
        if item["id"] != key or set(item) != {"id", "cases", *LANGUAGES}:
            raise ValueError(f"Unexpected challenge fields for {key}")
        for lang in LANGUAGES:
            content = item[lang]
            if set(content) != {"title", "intro", "task", "hint", "starter"} or not all(content.values()):
                raise ValueError(f"Missing instructions for {key}/{lang}")
        cases = item["cases"]
        if len(cases) < 3 or len({c["input"] for c in cases}) != len(cases):
            raise ValueError(f"Missing or duplicate test cases for {key}")
        for case in cases:
            if not isinstance(json.loads(case["input"]), list) or not isinstance(case["output"], str):
                raise ValueError(f"Bad test case for {key}")
        tasks.append(item)
    return tasks


def project(item, lang):
    text = item[lang]
    instructions = (TASKS / ("guide-" + lang + ".md")).read_text(encoding="utf-8")
    examples = "\n".join(f'| ~{c["input"]}~ | ~{c["output"]}~ |' for c in item["cases"]).replace("~", chr(96))
    columns = "Vhod | Izpis" if lang == "sl" else "Input | Output"
    readme = (f'# {text["title"]}\n\n{text["intro"]} {text["task"]}\n\n{text["hint"]}\n\n'
              f'| {columns} |\n| --- | --- |\n{examples}\n\n{instructions}')
    workflow = next(p for p in starter_files() if p.suffix == ".yml").read_text(encoding="utf-8")
    before, last = workflow.rsplit("      - run: ", 1)
    if last.strip() != "arcticc test tests":
        raise ValueError("Check the updated starter workflow before packaging challenges")
    return {"main.arcticc": text["starter"] + "\n", "README.md": readme,
            "cases.json": json.dumps(item["cases"], indent=2) + "\n",
            "check.py": (TASKS / "check.py").read_text(encoding="utf-8"),
            "LICENSE": (HERE / "LICENSE").read_text(encoding="utf-8"),
            ".github/workflows/arcticc.yml": before + "      - run: python3 check.py\n"}


def archive(path, files):
    with ZipFile(path, "x") as out:
        for name, value in sorted(files.items()):
            out.writestr(ZipInfo(name), value.encode("utf-8"), compress_type=ZIP_DEFLATED)


def solution(item, lang):
    return (TASKS / item["id"] / f"solution-{lang}.arcticc").read_text(encoding="utf-8")


def build_challenges(site):
    tasks = load_tasks()
    (site / "challenges.js").write_text("export const challenges = " + json.dumps(tasks, ensure_ascii=False)
                                       + ";\n", encoding="utf-8")
    pack = {"LICENSE": (HERE / "LICENSE").read_text(encoding="utf-8")}
    for lang in LANGUAGES:
        for part in ("teacher", "worksheet"):
            name = f"{part}-{lang}.md"
            pack[name] = (HERE / "education" / name).read_text(encoding="utf-8")
            printable = f"{part}-{lang}.html"
            pack[printable] = (site / printable).read_bytes().decode("utf-8")
        for item in tasks:
            name = f'{item["id"]}-{lang}'
            files = project(item, lang)
            archive(site / f"challenge-{name}.zip", files)
            for path, content in files.items():
                pack[f"students/{name}/{path}"] = content
            for path in ("check.py", "cases.json"):
                pack[f"solutions/{name}/{path}"] = files[path]
            pack[f"solutions/{name}/main.arcticc"] = solution(item, lang)
    archive(site / "school-kit.zip", pack)
    with ZipFile(site / "school-kit.zip") as kit:
        for name in kit.namelist():
            if name.endswith(".html") and kit.read(name) != (site / name).read_bytes():
                raise ValueError(f"Printed classroom material differs from the site: {name}")
            if name.startswith("students/"):
                _, project_name, path = name.split("/", 2)
                if path in ("check.py", "cases.json"):
                    if kit.read(name) != kit.read(f"solutions/{project_name}/{path}"):
                        raise ValueError(f"Different tests for {project_name}")


def verify(cli):
    for item in load_tasks():
        for lang in LANGUAGES:
            with tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                archive(root / "test.zip", project(item, lang))
                with ZipFile(root / "test.zip") as zipped:
                    zipped.extractall(root)
                command = [sys.executable, "-B", "check.py", "--arcticc", cli]
                attempt = subprocess.run(command, cwd=root, capture_output=True, encoding="utf-8")
                if attempt.returncode != 1 or attempt.stderr or "Input " not in attempt.stdout:
                    raise RuntimeError(f"Expected a valid but incomplete starter for {item['id']}/{lang}: {attempt}")
                (root / "main.arcticc").write_text(solution(item, lang), encoding="utf-8")
                print(item["id"], lang, flush=True)
                subprocess.run(command, cwd=root, check=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--arcticc", type=Path, required=True)
    verify(str(parser.parse_args().arcticc.resolve(strict=True)))
