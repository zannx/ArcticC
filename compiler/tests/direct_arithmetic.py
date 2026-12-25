#!/usr/bin/env python3
"""Check bounded integer programs and conservative hosted fallback."""
import argparse
from pathlib import Path
import subprocess
import sys
import tempfile
import textwrap
import unittest


class DirectArithmetic(unittest.TestCase):
    def invoke(self, *command):
        result = subprocess.run(command, cwd=self.root, input=b"", capture_output=True, timeout=60)
        self.assertEqual(result.returncode, 0, (command, result.stdout, result.stderr))
        self.assertEqual(result.stderr, b"")
        return result.stdout.replace(b"\r\n", b"\n")

    def compare(self, program, expected, *, direct):
        with tempfile.TemporaryDirectory(prefix="arcticc bounds ") as work:
            self.root = Path(work)
            entry = self.root / "main.arcticc"
            entry.write_text(textwrap.dedent(program), encoding="utf-8")
            output = self.root / ("app.exe" if sys.platform == "win32" else "app")
            reference = self.invoke(*self.cli, "run", entry)
            self.assertEqual(reference, expected.encode())
            log = self.invoke(*self.cli, "compile", "--verbose", entry, "-o", output)
            self.assertIn(b"Backend: self" if direct else b"Backend: self (hosted)", log.splitlines())
            self.assertEqual(output.read_bytes()[-8:] == b"AC64A001", not direct)
            self.assertEqual(self.invoke(output), reference)
            if direct:
                native = self.root / ("native.exe" if sys.platform == "win32" else "native")
                self.invoke(*self.cli, "selfhost", entry, "-o", native)
                self.assertEqual(output.read_bytes(), native.read_bytes())

    def test_nested_expressions_and_reassignment(self):
        self.compare("""
            x = -6;
            y = (3 + 4) * x;
            x = -y - (5 * 2);
            print(x + 10, (x - 32) * y);
        """, "42,0", direct=True)

    def test_counted_loop_with_independent_accumulators(self):
        self.compare("""
            limit = 10;
            total = 0;
            squares = 0;
            for (local i = 1; i <= limit; i = i + 1) {
                total = total + i;
                squares = squares - i * i;
            }
            print(total, squares, total - squares);
        """, "55,-385,440", direct=True)

    def test_signed_loop_and_empty_loop(self):
        self.compare("""
            x = 1;
            for (i = -5; i < 5; i = i + 1) { x = x + i * i; }
            for (j = 9; j < 1; j = j + 1) { x = x + j; }
            print(x, i + j);
        """, "86,14", direct=True)

    def test_wide_intermediate_with_small_final_value(self):
        self.compare("n = 100000; print(n * n - n * n);", "0", direct=False)

    def test_repeated_doubling_and_mutable_bound(self):
        self.compare("""
            n = 1;
            for (i = 0; i < 64; i = i + 1) { n = n + n; }
            print(n > 0);
        """, "true", direct=False)
        self.compare("""
            stop = 5;
            for (i = 0; i < stop; i = i + 1) { stop = stop - 1; }
            print(stop);
        """, "2", direct=False)

    def test_unproven_updates(self):
        self.compare("""
            n = 1;
            func change() { n = 100000; }
            change();
            print(n * n > 0);
        """, "true", direct=False)
        self.compare("""
            n = 1;
            for (i = 0; i < 3; i = i + 1) { n = n + i; n = n + 1; }
            print(n);
        """, "7", direct=False)

    def test_counter_and_accumulator_bounds(self):
        self.compare("""
            total = 2147483647;
            for (i = 0; i < 2; i = i + 1) { total = total + 1; }
            print(total);
        """, "2147483649", direct=False)
        self.compare("""
            for (i = 2147483647; i <= 2147483647; i = i + 1) { print(i); }
        """, "2147483647", direct=False)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, required=True, help="full ArcticC executable or ArcticC.dll")
    cli = parser.parse_args().cli.resolve(strict=True)
    DirectArithmetic.cli = ["dotnet", cli] if cli.suffix.lower() == ".dll" else [cli]
    unittest.main(argv=[sys.argv[0]], verbosity=2)