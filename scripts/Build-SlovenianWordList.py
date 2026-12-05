"""Build the Notepad word table from the published Gigafida word-frequency ZIP."""

import argparse
import csv
import io
import re
import struct
import zipfile
from pathlib import Path


MEMBER = "GF2.0-words-all-lowercase_forms-lemmas-parts_of_speech-taxonomy-short.tsv"
WORD = re.compile(r"[a-zčšž]{1,28}\Z")
WORD_LIMIT = 130_000


def load_words(archive: Path) -> list[bytes]:
    words: set[bytes] = set()
    with zipfile.ZipFile(archive) as source, source.open(MEMBER) as member:
        rows = csv.reader(io.TextIOWrapper(member, encoding="utf-8-sig", newline=""), delimiter="\t")
        for row in rows:
            if len(row) >= 5 and row[3] != "/" and row[4].isdecimal() and WORD.fullmatch(row[0]):
                words.add(row[0].encode("utf-8"))
                if len(words) == WORD_LIMIT:
                    return sorted(words)
    raise ValueError(f"Expected {WORD_LIMIT} distinct words in {MEMBER}.")


def write_table(words: list[bytes], output: Path) -> None:
    next_offset = 4 * (1 + len(words))
    with output.open("wb") as stream:
        stream.write(struct.pack("<I", len(words)))
        for word in words:
            stream.write(struct.pack("<I", next_offset))
            next_offset += len(word) + 1
        for word in words:
            stream.write(word + b"\0")
    print(f"{len(words):,} words, {next_offset:,} bytes")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path, help="GF2.0-words-all.zip from CLARIN.SI")
    parser.add_argument("output", type=Path, help="path to SlovenianWords.lex")
    args = parser.parse_args()
    write_table(load_words(args.archive), args.output)
