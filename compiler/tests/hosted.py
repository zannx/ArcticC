#!/usr/bin/env python3
"""Compare hosted ArcticC executables with the full CLI's interpreter."""
import argparse
from pathlib import Path
import subprocess
import sys
import tempfile
import textwrap
import unittest


class Hosted(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory(prefix="arcticc hosted ")
        self.addCleanup(work.cleanup)
        self.root = Path(work.name)

    def invoke(self, *command, exit_code=0):
        result = subprocess.run(command, cwd=self.root, input=b"", capture_output=True, timeout=60)
        self.assertEqual(result.returncode, exit_code, (command, result.stdout, result.stderr))
        return result.stdout.replace(b"\r\n", b"\n"), result.stderr.replace(b"\r\n", b"\n")

    def compare(self, program, expected="", error=None):
        # Fractional division selects the full numeric model even in tests
        # where the remaining statements also fit the standalone subset.
        entry = self.root / "main.arcticc"
        entry.write_text("ratio = 7 / 2;\n" + textwrap.dedent(program), encoding="utf-8")
        output = self.root / ("app.exe" if sys.platform == "win32" else "app")
        status = 1 if error else 0
        reference, reference_error = self.invoke(*self.cli, "run", entry, exit_code=status)
        self.assertEqual(reference, expected.encode("utf-8"))

        log, errors = self.invoke(*self.cli, "compile", "--backend", "self", "--verbose", entry, "-o", output)
        self.assertIn(b"Backend: self (hosted)", log)
        self.assertIn(b"Code: x64 AOT", log)
        self.assertEqual(output.read_bytes()[-8:], b"AC64A001")
        self.assertEqual(errors, b"")
        actual, actual_error = self.invoke(output, exit_code=status)
        fallback = self.root / ("bytecode.exe" if sys.platform == "win32" else "bytecode")
        self.invoke(*self.cli, "compile", "--backend", "bytecode", entry, "-o", fallback)
        self.assertEqual(fallback.read_bytes()[-8:], b"ACBC0001")
        self.assertEqual(self.invoke(fallback, exit_code=status), (actual, actual_error))
        self.assertEqual(actual, reference)
        if error:
            # The two runtimes may use different columns for the target
            # and index. Check the failure and the order of side effects.
            for message in (reference_error, actual_error):
                self.assertIn(error.encode("utf-8"), message)
        else:
            self.assertEqual(reference_error, b"")
            self.assertEqual(actual_error, b"")

    def test_nested_loop_and_switch_transfers(self):
        self.compare("""
            for (i = 0; i < 4; i = i + 1) {
                switch (i) {
                    case 0: continue;
                    case 1: while (true) { if (i == 1) { fallthrough; } }
                    case 2:
                        switch (i) {
                            case 2: print("two"); break;
                            default: print("one");
                        }
                        break;
                        print("unreachable");
                    default: while (true) { break; } print("three");
                }
                print(i);
            }
            for (;;) { break; }
            print(i);
        """, "one1two2three34")

    def test_switch_evaluates_only_reached_labels(self):
        self.compare("""
            func tick(n) { print(n); return n; }
            switch (tick(2)) {
                default: print("wrong");
                case tick(1): print("wrong");
                case tick(2): print("A"); fallthrough;
                case tick(3): print("B");
            }
            switch (9) {
                default: print("C"); fallthrough;
                case tick(4): print("D"); fallthrough;
            }
            switch (9) { case tick(5): print("wrong"); }
        """, "212AB4CD5")

    def test_lazy_boolean_operators(self):
        self.compare("""
            calls = 0;
            func tick(x) { calls = calls + 1; return x; }
            print(false and tick(true), true or tick(false),
                  true && tick(false), false || tick(true),
                  tick(true) xor tick(false), not false, calls);
        """, "false,true,false,true,true,true,4")

    def test_operator_ordinals_and_literal_kinds(self):
        self.compare("""
            print('š', 'a' == "a", null != false, 3 < ratio, ratio <= 3.5,
                  ratio > 3.5, 3 >= ratio, -ratio + 4, 9 - 5, 6 * 7, 7 / 2, 8 % 3);
        """, "š,false,true,true,true,false,false,0.5,4,42,3.5,2")

    def test_nested_calls_labels_and_defaults(self):
        self.compare("""
            count = 0;
            func next() { count = count + 1; return count; }
            func join(a, b, c = 9) { return a*100 + b*10 + c; }
            func factorial(n, acc = 1) {
                if (n == 0) { return acc; }
                return factorial(acc: acc*n, n: n-1);
            }
            func opts(a = null, b = -1.5, c = "č", d = false) {
                print(a == null, b, c, d);
            }
            type Pair { left; right; }
            p = Pair(right: join(c: next(), a: next(), b: next()), left: join(next(), next()));
            print(p.left, p.right, count, factorial(n: 5));
            opts(d: true);
        """, "459,231,5,120true,-1.5,č,true")

    def test_scopes_and_captured_bindings(self):
        self.compare("""
            total = 10;
            x = 20;
            func outer(x) {
                func add(n) { x = x + n; total = total + 1; return x; }
                { local x = 100; print(x, add(2)); }
                return add(3);
            }
            print(outer(5), outer(1), total, x);
        """, "100,7100,310,6,14,20")

    def test_aliased_module_state_and_member_calls(self):
        (self.root / "store.arcticc").write_text(textwrap.dedent("""
            print("init");
            counter = 0;
            export type Item { value; tag; }
            export func next(step = 1) { counter = counter + step; return counter; }
            export func pair(a, b = "Č") { return Item(tag: b, value: a); }
        """), encoding="utf-8")
        self.compare("""
            import "./store.arcticc" as first;
            import "./store.arcticc" as second;
            counter = 90;
            rec = first.pair(b: second.next(), a: first.next(step: 3));
            print(rec.value, rec.tag, second.pair(42).tag, first.next(), counter);
        """, "init4,1,Č,5,90")

    def test_index_member_and_element_loop(self):
        self.compare("""
            type Box { value; }
            data = [Box(0), Box(1)];
            func target() { print("T"); return data; }
            func index() { print("I"); return 0; }
            func value() { print("V"); return ratio; }
            target()[index()] = Box(value());
            target()[index()].value = value() + 1;
            table = dict();
            table["boxes"] = data;
            for (item : table["boxes"]) { print(item.value); }
            print(table["absent"] == null, len([]));
        """, "TIVTIV4.51true,0")

    def test_earlier_arguments_survive_collection(self):
        self.compare("""
            type Pair { a; b; }
            func allocate() {
                for (i = 0; i < 5000; i = i + 1) {
                    temp = [Pair(i, i + 1), Pair(i, i + 2)];
                }
                return temp[1].b;
            }
            func consume(first, second) { return first[0].b + second; }
            print(consume([Pair(0, 7)], allocate()));
        """, "5008")

    def test_standard_library_digest(self):
        self.compare("""
            import "std:crypto" as crypto;
            print(crypto.sha256("abc"));
        """, "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")

    def test_web_and_data_modules(self):
        self.compare(r"""
            import "std:web" as web;
            import "std:csv" as csv;
            import "std:json" as json;
            import "std:yaml" as yaml;
            import "std:xml" as xml;
            payload = json.parse("{\"ok\":true}");
            print(web.kind(payload), web.kind(payload["ok"]), web.kind(null),
                  web.kind([]), web.kind(list()), web.kind("x"), web.kind('x'), web.kind(1));
            print(csv.parse("a,b\n1,2")[1][0], yaml.parse("key: ok")["key"],
                  xml.stringify(xml.parse("<p>hi</p>")));
        """, "object,boolean,null,array,array,string,other,number1,ok,<p>hi</p>")

    def test_worker_callbacks(self):
        self.compare("""
            import "std:async" as tasks;
            func times(n, multiplier = 2) { return n * multiplier; }
            func worker(n) { return times(n) + 1; }
            jobs = [tasks.spawn("worker", 10), tasks.spawn("worker", 20)];
            results = tasks.joinAll(jobs);
            print(results[0], results[1]);
        """, "21,41")

    def test_zero_register_block_and_large_output(self):
        # Emit several full output buffers followed by empty and nonempty bodies.
        self.compare("n = 0;\n" + "n = n + 1;\n" * 512 + """
            func empty() {}
            func nothing() { return; }
            print(n, empty() == null, nothing() == null);
        """, "512,true,true")

    def test_argument_validation_before_side_effects(self):
        self.compare("""
            func side() { print("unexpected"); return 1; }
            func take(a) { return a; }
            take(b: side());
        """, error="Unknown argument 'b'")

    def test_index_validation_before_value(self):
        self.compare("""
            func side() { print("unexpected"); return 1; }
            items = [0];
            items[2] = side();
        """, error="Array index 2")

    def test_list_index_rechecked_after_value(self):
        self.compare("""
            items = list();
            push(items, 2);
            func shrink() { print("rhs"); return pop(items); }
            items[0] = shrink();
        """, "rhs", error="length 0")

    def test_member_validation_before_value(self):
        self.compare("""
            type Box { value; }
            func side() { print("unexpected"); return 1; }
            box = Box(0);
            box.missing = side();
        """, error="has no field 'missing'")

    def test_short_circuit_requires_boolean(self):
        self.compare('print(false or 123);', error="requires boolean values")

    def test_return_validation_before_value(self):
        self.compare('return print("unexpected");', error="only valid inside a function")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, required=True, help="full ArcticC executable or ArcticC.dll")
    cli = parser.parse_args().cli.resolve(strict=True)
    Hosted.cli = ["dotnet", cli] if cli.suffix.lower() == ".dll" else [cli]
    unittest.main(argv=[sys.argv[0]], verbosity=2)
