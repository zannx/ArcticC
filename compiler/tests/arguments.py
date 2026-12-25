#!/usr/bin/env python3
"""Check native argument binding, evaluation order and variadic printing."""
import argparse
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


def run(executable, data, *args):
    return subprocess.run([executable, *args], input=data, capture_output=True, timeout=30)


class NativeProgram(unittest.TestCase):
    def execute(self, source, expected, *args):
        result = run(self.compiler, source.encode(), *args)
        self.assertEqual(result.returncode, 0, result.stderr)
        with tempfile.TemporaryDirectory() as d:
            path = Path(d) / ("sample.exe" if sys.platform == "win32" else "sample")
            path.write_bytes(result.stdout)
            path.chmod(0o755)
            program = run(path, b"")
        self.assertEqual(program.returncode, 0, program.stderr)
        self.assertEqual(program.stderr, b"")
        self.assertEqual(program.stdout, expected.encode())


class Arguments(NativeProgram):
    def test_typed_example(self):
        path = Path(__file__).resolve().parents[2] / "Examples" / "typed.arcticc"
        self.execute(path.read_text(encoding="utf-8-sig"), "22 C")

    def test_defaults(self):
        self.execute("""
            func sample(x, delta: number = -1.5, note="!", show: bool = true) {
                if (show) { print(note, x+delta); }
            }
            sample(3);
            sample(5, show: false);
            sample(note: "?", x: 7);
            sample(3, -3, note: ".");
        """, "!,1.5?,5.5.,0")

    def test_records_and_nested_calls(self):
        source = """
            type Reading { value: number; unit: string = "C"; }
            func add(x: Reading, n = 1): Reading {
                return Reading(unit: x.unit, value: x.value + n);
            }
            x = 20;
            y = add(n: 2, x: add(x: Reading(value: x)));
            z = add(x: Reading(unit: "K", value: 272), n: y.value);
            print(x, y.value, y.unit, z.value, z.unit, add(Reading(4)).value);
        """
        for flags in ([], ["--no-opt"]):
            self.execute(source, "20,23,C,295,K,5", *flags)

    def test_evaluate_once_left_to_right(self):
        self.execute("""
            counter=0;
            func next(){counter=counter+1;return counter;}
            func join(a,b,c){return a*100+b*10+c;}
            type Triple { a; b; c; }
            x=join(c:next(),a:next(),b:next());
            t=Triple(next(),c:next(),b:next());
            print(x,t.a,t.b,t.c,counter);
        """, "231,4,6,5,6")

    def test_nested_recursion(self):
        self.execute("""
            func factorial(n, acc=1) {
                if (n==0) {return acc;}
                return factorial(acc:acc*n, n:n-1);
            }
            print(factorial(n:5), factorial(4,acc:2));
        """, "120,48")

    def test_print(self):
        self.execute("""
            func fun(){print("before ");return 3;}
            print("one",2,fun(),true,1.25);
        """, "before one,2,3,true,1.25")
        self.execute('#jezik sl\nizpiši("Temperatura", 21, "C\\n");', "Temperatura,21,C\n")

    def test_bad_arguments(self):
        cases = [
            ("func f(x,y=1){} f(x:1, 2);", "positional argument after named"),
            ("func f(x,y=1){} f(1, x:2);", "duplicate argument"),
            ("func f(x,y=1){} f(x:1,x:2);", "duplicate argument"),
            ("func f(x,y=1){} f(z:1);", "unknown argument name"),
            ("func f(x,y=1){} f(y:1);", "too few arguments"),
            ("func f(x=1,y){}", "required parameter after optional"),
            ("func f(x=1+2){}", "expected literal default"),
            ("func f(x:bool=1){}", "type mismatch"),
            ("func f(x=1){} f(x:true);", "type mismatch"),
            ("func f(x=1){} f(1,2);", "too many arguments"),
            ("type A{x;y;} A(y:1);", "missing record fields"),
            ("type A{x;y;} A(y:1,y:2);", "duplicate argument"),
            ("type A{x;y;} A(x:1,z:2);", "unknown argument name"),
            ("type A{x;y;} A(1,2,3);", "too many record fields"),
            ("type A{x:bool=1;}", "type mismatch"),
            ("print(x:1);", "builtin requires positional arguments"),
            ("print();", "too few arguments"),
            ("print(0,[]);", "print requires"),
        ]
        for source, expected in cases:
            with self.subTest(source=source):
                result = run(self.compiler, source.encode())
                self.assertEqual(result.returncode, 1)
                self.assertEqual(result.stdout, b"")
                self.assertIn(expected.encode(), result.stderr)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("out", type=Path, help="directory produced by bootstrap/build.py")
    name = "arcticc2.exe" if sys.platform == "win32" else "arcticc2"
    Arguments.compiler = parser.parse_args().out.resolve() / name
    unittest.main(argv=[sys.argv[0]], verbosity=2)
