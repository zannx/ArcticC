#!/usr/bin/env python3
"""Exercise the native module loader against source files on disk."""
import argparse
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


class Modules(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name) / "č š ž"
        self.root.mkdir()
        self.entry = self.root / "main.arcticc"
        self.program = self.root / ("app.exe" if sys.platform == "win32" else "app")

    def module(self, name, source):
        path = self.root / (name + ".arcticc")
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(source.encode("utf-8"))

    def compile(self, source):
        self.module("main", source)
        return subprocess.run([self.cc, self.entry, "-o", self.program],
                              cwd=self.root.parent, capture_output=True, timeout=15)

    def emits(self, source, expected):
        p = self.compile(source)
        self.assertEqual(p.returncode, 0, p.stderr)
        output = subprocess.run([self.program], capture_output=True, timeout=15)
        self.assertEqual(output.returncode, 0, output.stderr)
        self.assertEqual(output.stdout, expected.encode("utf-8"))

    def rejects(self, source, message):
        p = self.compile(source)
        self.assertEqual(p.returncode, 1, p.stderr)
        self.assertIn(message.encode(), p.stderr)
        self.assertEqual(p.stdout, b"")
        self.assertFalse(self.program.exists())

    def test_scoped_state_and_aliases(self):
        self.module("lib/store", 'calls=0;print("init");func bump(){ calls=calls+1;return calls;}')
        self.emits('''calls=9;
            import lib.store; import "./lib/./store.arcticc" as alt;
            import lib.store; print(store.bump());print(alt.bump());
            print(store.calls);print(calls);''', "init1229")

    def test_nested_alias_and_importer_directory(self):
        self.module("impl/amount", 'import "../common.arcticc" as util;'
                                  'func twice(n){return util.sum(n,n);}')
        self.module("common", "func sum(x,y){return x+y;}")
        self.emits("import impl.amount as a;print(a.twice(21));print(a.util.sum(4,5));", "429")

    def test_inline_source_order_and_deduplication(self):
        self.module("add two", 'x=x+2;print(x);')
        self.emits('''x=10;
            import "./add two.arcticc"; import "./lib/../add two.arcticc";
            print(x);''', "1212")

    def test_explicit_exports_and_name_collisions(self):
        self.module("first", "func impl(n){return n*2;} export func main(x){return impl(x);}")
        self.module("second", "func impl(n){return n+2;} export func main(x){return impl(x);}")
        self.emits("""import first;import second;func impl(n){return n;}
            print(first.main(5));print(second.main(5));print(impl(5));""", "1075")

    def test_exported_record_fields(self):
        self.module("prices", """value=1;export type Price { value:number; label:string; }
             export func make(v):Price{return Price(v+value,"EUR");}""")
        self.emits("""import prices;
            func read(p:prices.Price){return p.value;}
            p=prices.make(10);p.value=p.value+1;print(read(p));print(p.label);""", "12EUR")

    def test_source_local_language(self):
        self.module("racun", """\ufeff° komentar °\r\n#jezik sl\r\n
            export func krat(n: število): število {
                če (res in ne neres) { vrni n*2; } sicer { vrni 0; }
            }""")
        self.emits("import racun;res=21;print(racun.krat(res));", "42")

    def test_slovene_entry(self):
        self.module("lib/price", "func value(n){return n*2;}")
        self.emits("#jezik sl\nuvozi lib.price kot cena;izpiši(cena.value(21));", "42")

    def test_opaque_strings_and_comments(self):
        self.module("x", "func answer(){return 42;}")
        self.emits(r'''° import not_found; ° import° OK °x;print("literal \"import x;\" ");
            print(x.answer());''', 'literal "import x;" 42')

    def test_cycles_and_depth(self):
        self.module("lib/a", 'import "../main.arcticc" as back;')
        self.rejects("import lib.a;", "circular module import")
        for i in range(66):
            self.module("m" + str(i), f"import m{i+1};")
        self.rejects("import m0;", "depth exceeds 64")

    def test_bad_imports(self):
        self.module("a", "secret=42;export func get(){return secret;}")
        self.module("b", "v=1;")
        for source, msg in [
            ("import a;print(a.secret);", "private module member"),
            ("import a;print(a.missing);", "unknown module member"),
            ('import "./a.arcticc";', "requires an alias"),
            ("import b;b.v=42;", "cannot assign to a module member"),
            ("import a;import b as a;", "alias conflicts"),
            ("import a;a=4;", "alias conflicts"),
            ("import a;print(a);", "expected a member"),
            ("import b; print(v);", "uninitialized variable"),
            ("import missing;", "cannot open imported source"),
            ("import x.;", "expected module name"),
            ("import b", "expected ';'"),
            ("func foo(){import b;}", "outside top level"),
            ('import "std:unknown" as missing;', "unknown standard module"),
        ]:
            with self.subTest(source=source):
                self.rejects(source, msg)

    def test_bundled_modules(self):
        self.emits('''import "std:math" as math;
            import "std:collections" as c;
            import "std:string" as text;
            import "std:test" as test;
            q=c.queue();c.enqueue(q,math.clamp(23,1,20));
            test.equal(c.peek(q),20);
            print(c.dequeue(q));print(text.trim(" abc "));''', "20abc")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("compiler", type=Path, help="path to the native ArcticC 2 compiler")
    Modules.cc = parser.parse_args().compiler.resolve(strict=True)
    unittest.main(argv=[sys.argv[0]], verbosity=2)
