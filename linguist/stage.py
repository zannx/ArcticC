"""Preview a local Linguist change. Only --apply writes to the supplied checkout."""

import argparse
import difflib
import json
from pathlib import Path
import re
import subprocess
import sys

KIT = Path(__file__).resolve().parent
LANGUAGES = Path("lib/linguist/languages.yml")
TEST = Path("test/test_blob.rb")
SAMPLES = Path("samples/ArcticC")
EXPECTED = {
    "alerts.arcticc": "Alarm at 1\nCleared at 4\n",
    "deliveries.arcticc": "A x 2\nB x 1\n",
    "pretok.arcticc": "Najdaljše preseganje: 15 min\n",
    "rezervacije.arcticc": "8-9\n12-14\n15-16\n",
    "inventory.arcticc": "B12 x 2\nR07 x 3\n",
    "poraba.arcticc": "Poraba: 34 kWh\n",
}


def local_files():
    grammar = KIT.parent / "editors/grammar"
    filename = "syntaxes/arcticc.tmLanguage.json"
    rules = json.loads((grammar / filename).read_bytes())
    package = json.loads((grammar / "package.json").read_bytes())
    registration = {"language": "arcticc", "scopeName": "source.arcticc", "path": "./" + filename}
    if (rules.get("scopeName") != "source.arcticc" or rules.get("fileTypes") != ["arcticc"]
            or not rules.get("patterns") or registration not in package["contributes"]["grammars"]):
        raise ValueError("Check the standalone grammar's file types, scope and registration.")
    if package.get("license") != "MIT":
        raise ValueError("Review the grammar license.")
    for license_path in (grammar / "LICENSE", KIT / "samples/LICENSE"):
        if not license_path.read_text(encoding="utf-8").startswith("MIT License"):
            raise ValueError(f"Check the license in {license_path}.")

    snippet = (KIT / "languages.yml").read_text(encoding="utf-8")
    if not re.fullmatch(r'ArcticC:\n  type: programming\n  color: "#[0-9A-Fa-f]{6}"\n'
                        r'  extensions:\n  - "\.arcticc"\n  tm_scope: source\.arcticc\n  ace_mode: text\n', snippet):
        raise ValueError("Review the language entry. Leave language_id to script/update-ids.")
    samples = {}
    if {path.name for path in (KIT / SAMPLES).glob("*.arcticc")} != set(EXPECTED):
        raise ValueError("Check that every sample has an expected output.")
    for filename in EXPECTED:
        path = SAMPLES / filename
        source = (KIT / path).read_text(encoding="utf-8")
        if "SPDX-License-Identifier: MIT" not in source:
            raise ValueError(f"Missing sample license in {path}.")
        samples[path] = source
    return snippet, samples


def verify_samples(compiler):
    command = ["dotnet", compiler] if compiler.lower().endswith(".dll") else [compiler]
    for filename, expected in EXPECTED.items():
        path = str(KIT / SAMPLES / filename)
        for arguments in (["check", "--strict", path], ["run", path]):
            result = subprocess.run(command + arguments, capture_output=True, encoding="utf-8", timeout=30)
            if result.returncode or (arguments[0] == "run" and result.stdout != expected):
                raise ValueError(f"{filename} failed {arguments[0]}: {result.stderr or result.stdout!r}")
        print(f"Checked and ran {filename}", file=sys.stderr)


def plan(root):
    snippet, samples = local_files()
    for path in (LANGUAGES, TEST, SAMPLES):
        target = root / path
        if target.resolve() != target:
            raise ValueError(f"Refusing a redirected destination: {target}")
    if (root / SAMPLES).exists():
        raise ValueError("The ArcticC samples directory already exists.")
    original = (root / LANGUAGES).read_bytes().decode("utf-8")
    tests = (root / TEST).read_bytes().decode("utf-8")
    if re.search(r"\barcticc\b", original, re.I) or "test_arcticc" in tests:
        raise ValueError("Existing ArcticC name, scope, extension or test. Recheck upstream first.")

    # Preserve upstream comments, ordering and quoting instead of serializing all of YAML.
    keys = re.findall(r"^([^\s#][^\r\n]*):\r?$", original, re.M)
    if "Arc" not in keys or keys[keys.index("Arc") + 1:keys.index("Arc") + 2] != ["ArkTS"]:
        raise ValueError("Language ordering changed. Review the insertion point.")
    anchor = "  def test_language"
    if tests.splitlines().count(anchor) != 1:
        raise ValueError("The upstream blob test layout changed.")
    assertions = "".join(
        f'    assert_equal "ArcticC", sample_blob_memory("ArcticC/{filename}").language.name\n'
        for filename in EXPECTED
    )
    test = "  def test_arcticc\n" + assertions + "  end\n\n"
    edits = {}
    for path, body, marker, addition in ((LANGUAGES, original, "ArkTS:", snippet), (TEST, tests, anchor, test)):
        pos = body.index("\n" + marker) + 1
        if "\r\n" in body:
            addition = addition.replace("\n", "\r\n")
        edits[path] = (body, body[:pos] + addition + body[pos:])
    for path, source in samples.items():
        edits[path] = ("", source)
    return edits


def apply(root, edits):
    status = subprocess.run(["git", "status", "--porcelain", "--", str(LANGUAGES), str(TEST), str(SAMPLES)],
                            cwd=root, capture_output=True, check=True)
    if status.stdout:
        raise ValueError("The target files have local changes. Use a fresh Linguist checkout.")
    for path, (before, _) in edits.items():
        if before and (root / path).read_bytes() != before.encode("utf-8"):
            raise ValueError(f"{path} changed during staging.")
    (root / SAMPLES).mkdir()
    for path, (before, after) in edits.items():
        with (root / path).open("wb" if before else "xb") as file:
            file.write(after.encode("utf-8"))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("checkout", type=Path, nargs="?", help="local github-linguist/linguist checkout")
    parser.add_argument("--compiler", help="run every sample with an ArcticC executable or ArcticC.dll")
    parser.add_argument("--apply", action="store_true", help="write the previewed files to a clean checkout")
    args = parser.parse_args()
    if args.apply and not args.checkout:
        parser.error("--apply requires a local Linguist checkout")
    try:
        local_files()
        if args.compiler:
            verify_samples(args.compiler)
        if args.checkout:
            root = args.checkout.resolve(strict=True)
            edits = plan(root)
            if args.apply:
                apply(root, edits)
                print("Local changes written. Grammar registration and script/update-ids remain.", file=sys.stderr)
            else:
                for path, (before, after) in edits.items():
                    sys.stdout.writelines(difflib.unified_diff(
                        before.splitlines(True), after.splitlines(True),
                        "a/" + path.as_posix() if before else "/dev/null", "b/" + path.as_posix()))
        else:
            print("Local metadata, licenses, samples and grammar registration agree.")
    except (ValueError, KeyError, OSError, subprocess.SubprocessError) as error:
        parser.exit(1, f"Cannot prepare Linguist changes: {error}\n")


if __name__ == "__main__":
    main()
