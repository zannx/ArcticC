#!/usr/bin/env python3
"""Compare the full CLI's default compiler with GCC, run and the native compiler."""
import argparse
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


EXAMPLES = Path(__file__).resolve().parents[2] / "Examples"
SUFFIX = ".exe" if sys.platform == "win32" else ""


class Compatibility(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory(prefix="arcticc compatibility ")
        self.addCleanup(work.cleanup)
        self.work = Path(work.name)

    def invoke(self, *command, exit_code=0):
        result = subprocess.run(command, cwd=self.work, input=b"", capture_output=True, timeout=120)
        self.assertEqual(result.returncode, exit_code, (command, result.stdout, result.stderr))
        # Windows GCC writes CRLF through the C runtime, while selfhost writes LF.
        return result.stdout.replace(b"\r\n", b"\n"), result.stderr.replace(b"\r\n", b"\n")

    def source(self, text):
        path = self.work / "main.arcticc"
        path.write_text(text, encoding="utf-8")
        return path

    def build(self, source, name, *options):
        path = self.work / (name + SUFFIX)
        log, errors = self.invoke(*self.cli, "compile", *options, source, "-o", path)
        self.assertEqual(errors, b"")
        self.assertTrue(path.is_file(), log)
        return path, log

    def compare(self, source, expected, backend=None, exit_code=0):
        if isinstance(source, str):
            source = self.source(source)
        reference = self.invoke(*self.cli, "run", source, exit_code=exit_code)
        self.assertEqual(reference[0], expected.encode("utf-8"))
        if not exit_code:
            self.assertEqual(reference[1], b"")

        # Never pass --gcc to an automatic build, as it would force the GCC route.
        flags = ["--verbose"] if backend == "gcc" else []
        default, log = self.build(source, "default", *flags)
        gcc, _ = self.build(source, "gcc", "--backend", "gcc")
        if backend == "gcc":
            self.assertIn(b"Backend: gcc", log)
        elif backend == "self":
            native = self.work / ("native" + SUFFIX)
            self.invoke(*self.cli, "selfhost", source, "-o", native)
            self.assertEqual(default.read_bytes(), native.read_bytes())
            self.assertNotEqual(default.read_bytes(), gcc.read_bytes())

        self.assertEqual(self.invoke(gcc, exit_code=exit_code), reference)
        self.assertEqual(self.invoke(default, exit_code=exit_code), reference)

    def test_integer_expression(self):
        self.compare("print(6 * 7);", "42", "self")

    def test_hello(self):
        self.compare(EXAMPLES / "hello.arcticc", "Hello, world!\n", "self")

    def test_typed_record(self):
        self.compare(EXAMPLES / "typed.arcticc", "22 C", "self")

    def test_strings_are_not_division(self):
        self.compare('° 7/2 ° print("7 / 2");', "7 / 2", "self")

    def test_imported_division(self):
        (self.work / "math.arcticc").write_text("export func half(x){return x/2;}", encoding="utf-8")
        self.compare('import "./math.arcticc" as m; print(m.half(7));', "3.5", "gcc")

    def test_force_self(self):
        source = self.source("print(7 / 2);")
        exe, log = self.build(source, "self", "--verbose", "--backend", "self")
        self.assertIn(b"Backend: self", log)
        self.assertEqual(self.invoke(exe), (b"3", b""))

    def test_default_destination_and_overwrite_guard(self):
        source = self.source("print(42);")
        output = self.work / ("main" + SUFFIX)
        self.invoke(*self.cli, "compile", source)
        expected = output.read_bytes()
        self.assertEqual(self.invoke(output), (b"42", b""))
        self.invoke(*self.cli, "compile", source, exit_code=2)
        self.assertEqual(output.read_bytes(), expected)

    def test_division(self):
        self.compare("print(7 / 2);", "3.5", "gcc")

    def test_division_in_branch(self):
        self.compare("""
            func half(n) { return n / 2; }
            if (half(7) > 3) { print("high"); } else { print("low"); }
        """, "high", "gcc")

    def test_concatenation(self):
        self.compare('print("ratio=" + (7 / 2), 1 + "2", "3" + 4 + 5, "ok=" + true);',
                     "ratio=3.5,12,345,ok=true", "gcc")

    def test_print_values(self):
        self.compare('print("X", null, true, [1, 2]);', "X,,true,<array>", "gcc")

    def test_shadowed_print(self):
        self.compare("func print(n) { izpisi(n * 2); } print(21);", "42", "gcc")

    def test_integer_overflow(self):
        self.compare("print(100000 * 100000 * 100000 * 10000 < 0);", "false", "gcc")

    def test_decimal_precision(self):
        self.compare("print(0.00001 * 0.00001 > 0);", "true", "gcc")

    def test_project_dependency(self):
        self.compare(EXAMPLES / "project-tools", "Tocke: 13\n", "gcc")

    def test_records_and_collections(self):
        self.compare(EXAMPLES / "language-features.arcticc", "Tocki: 2\nA: 1, 5\nB: 7, 3\n", "gcc")

    def test_slovene_control_flow(self):
        self.compare(EXAMPLES / "slovenski-keywordi.arcticc", "Vsota od 1 do 6 je 21.\n")

    def test_runtime_diagnostic(self):
        self.compare("print(1 / 0);", "", "gcc", exit_code=1)

    def test_syntax_error(self):
        source = self.source("print(6 * );")
        reference = self.invoke(*self.cli, "run", source, exit_code=1)
        self.assertIn(b"error:", reference[1])
        for name, options in [("default", []), ("gcc", ["--backend", "gcc"])]:
            with self.subTest(compiler=name):
                path = self.work / (name + SUFFIX)
                result = self.invoke(*self.cli, "compile", *options, source, "-o", path, exit_code=1)
                self.assertEqual(result, reference)
                self.assertFalse(path.exists())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, required=True, help="full ArcticC executable or ArcticC.dll")
    parser.add_argument("--gcc", type=Path, help="put the directory containing gcc on PATH")
    args = parser.parse_args()
    cli = args.cli.resolve(strict=True)
    Compatibility.cli = ["dotnet", cli] if cli.suffix.lower() == ".dll" else [cli]
    if args.gcc:
        if not args.gcc.is_file():
            parser.error(f"GCC not found at {args.gcc}")
        os.environ["PATH"] = str(args.gcc.absolute().parent) + os.pathsep + os.environ.get("PATH", "")
    unittest.main(argv=[sys.argv[0]], verbosity=2)
