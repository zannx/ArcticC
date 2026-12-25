#!/usr/bin/env python3
"""Exercise a freshly bootstrapped native compiler, including its generated programs."""
import argparse
import random
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import unittest

COMPILER = Path(__file__).resolve().parents[1]
SUFFIX = ".exe" if sys.platform == "win32" else ""


def pipe(path, data, *args):
    return subprocess.run([path, *args], input=data, capture_output=True, timeout=20)


class Native(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.work = Path(directory.name)

    def put(self, name, image):
        path = self.work / (name + SUFFIX)
        path.write_bytes(image)
        path.chmod(0o755)
        return path

    def compile(self, source, compiler=None):
        data = source.encode() if isinstance(source, str) else source
        result = pipe(compiler or self.compiler, data)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stderr, b"")
        self.assertTrue(result.stdout.startswith(b"MZ" if SUFFIX else b"\x7fELF"))
        return result.stdout

    def execute(self, source, expected, data=b""):
        result = pipe(self.put("program", self.compile(source)), data)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stderr, b"")
        self.assertEqual(result.stdout, expected.encode() if isinstance(expected, str) else expected)

    def test_self_compilation(self):
        sys.path.insert(0, str(COMPILER / "bootstrap"))
        from build import source_bytes
        source = source_bytes(bool(SUFFIX))
        self.assertEqual(source, (self.out / "compiler.arcticc").read_bytes(),
                         "Rebuild after editing the compiler")
        expected = self.compiler.read_bytes()
        for name in ("stage1", "stage2", "arcticc"):
            stage = self.out / (name + SUFFIX)
            self.assertEqual(stage.read_bytes(), expected)
            self.assertEqual(self.compile(source, stage), expected)

    def test_change_the_compiler_and_bootstrap_back(self):
        source = (self.out / "compiler.arcticc").read_bytes()
        # A compiler with its optimization pass removed should emit different
        # code and still be able to recover the original optimizing compiler.
        altered = source.replace(b"optimize();", b"")
        self.assertNotEqual(altered, source)
        plain = self.put("plain", self.compile(altered))
        program = "print(2 * 3 * 7);"
        a = self.compile(program, plain)
        b = self.compile(program)
        self.assertEqual(a, pipe(self.compiler, program.encode(), "--no-opt").stdout)
        self.assertNotEqual(a, b)
        self.assertEqual(b, self.compile("print(42);"))
        self.assertEqual(pipe(self.put("unfolded", a), b"").stdout, b"42")
        # The restored compiler itself is unoptimized, but contains the
        # optimization pass. It must now reproduce the optimized binary.
        restored = self.put("restored", self.compile(source, plain))
        self.assertEqual(self.compile(program, restored), b)
        self.assertEqual(self.compile(source, restored), self.compiler.read_bytes())

    def test_cross_compiler(self):
        sys.path.insert(0, str(COMPILER / "bootstrap"))
        from build import source_bytes
        target = "linux-x64" if SUFFIX else "windows-x64"
        cross = self.out / ("arcticc-" + target + SUFFIX)
        self.assertEqual(self.compile(source_bytes(not SUFFIX)), cross.read_bytes())
        result = pipe(cross, b"print(6 * 7);")
        self.assertEqual(result.returncode, 0, result.stderr)
        if SUFFIX:
            self.assertTrue(result.stdout.startswith(b"\x7fELF\x02\x01"))
            self.assertEqual(result.stdout[18:20], b"\x3e\x00")
        else:
            self.assertTrue(result.stdout.startswith(b"MZ"))
            self.assertEqual(result.stdout[64:70], b"PE\0\0\x64\x86")

    def test_native_build_from_source_tree(self):
        manifest = COMPILER / ("windows-x64.txt" if SUFFIX else "linux-x64.txt")
        rebuilt = self.work / ("rebuilt" + SUFFIX)
        p = pipe(self.compiler, b"", "--sources", manifest, "-o", rebuilt)
        self.assertEqual(p.returncode, 0, p.stderr)
        self.assertEqual(rebuilt.read_bytes(), self.compiler.read_bytes())
        self.assertEqual(pipe(rebuilt, b"print(6 * 7);").stdout, self.compile("print(42);"))

    def test_source_list(self):
        folder = self.work / "več datotek"
        folder.mkdir()
        names = folder / "sources.txt"
        (folder / "main.arcticc").write_bytes(b"print(double(21));")
        (folder / "twice.arcticc").write_bytes(b"\xef\xbb\xbffunc double(n){\r\nreturn n*2;}")
        names.write_bytes(b"main.arcticc\r\n\r\ntwice.arcticc")
        result = pipe(self.compiler, b"", "--check", "--sources", names)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout, b"OK\n")
        for bad in (b"", b"../missing", b"/path", b"unavailable.arcticc"):
            names.write_bytes(bad)
            result = pipe(self.compiler, b"", "--check", "--sources", names)
            self.assertEqual(result.returncode, 1)
            self.assertEqual(result.stdout, b"")

    def test_record_references_and_inferred_returns(self):
        self.execute("""
            type Point{x; y;}
            type Shape{point:Point; visible:bool; name:string;}
            func move(p:Point){p.x=p.x+1;return p;}
            func position(s){return s.point.x;}
            p=Point(1,2);
            s=Shape(p,true,"square");
            print(move(p).x);
            assert(position(s)==2);
            s.point.y=7;
            print(p.y,s.visible,s.name);
        """, "27,true,square")

    def test_enum_constants(self):
        source = b"""
            enum Mode { Idle, Fail = -2; Retry; Ready = +7, }
            enum Limits { Low = -2147483648, Next, High = 2147483647, Back = Mode.Ready }
            type Status { code:number = Mode.Idle; }
            func choose(n:number = Mode.Retry) {
                switch(n) {
                    case Mode.Fail: print("fail");
                    case Mode.Retry: print("retry");
                    case 0: print("idle");
                    case Mode.Ready: print("ready");
                }
            }
            enum = Status();
            choose(); choose(enum.code);
            print(Mode.Ready + 1, Limits.Low, Limits.Next, Limits.High, -Limits.Low, Limits.Back);
        """
        for flags in ([], ["--no-opt"]):
            result = pipe(self.compiler, source, *flags)
            self.assertEqual(result.returncode, 0, result.stderr)
            program = pipe(self.put("enum", result.stdout), b"")
            self.assertEqual(program.returncode, 0, program.stderr)
            self.assertEqual(program.stdout, b"retryidle8,-2147483648,-2147483647,2147483647,2147483648,7")
        self.assertEqual(self.compile("enum X{A=42} print(X.A);"), self.compile("print(42);"))
        self.execute("#jezik sl\nnaštevanje Črka { A; Š; } izberi(Črka.Š){primer Črka.A: privzeto: izpiši(Črka.Š);}", "1")

    def test_file_local_enums(self):
        (self.work / "inline.arcticc").write_text("enum E{A=7} print(E.A);", encoding="utf-8")
        (self.work / "library.arcticc").write_text(
            "#jezik sl\nnaštevanje E{A=2} export func read(){vrni E.A;}", encoding="utf-8")
        source = self.work / "main.arcticc"
        source.write_text('enum E{A=5} import "inline.arcticc"; import library; print(E.A,library.read());',
                          encoding="utf-8")
        program = self.work / ("enums" + SUFFIX)
        result = pipe(self.compiler, b"", source, "-o", program)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(pipe(program, b"").stdout, b"75,2")

    def test_strings_and_interpolation(self):
        self.execute('func g(){return "abc";}print(g()+g());', "abcabc")
        self.execute('func f(p){return p+p;}func g(p){return f(p);}print(g("a"));', "aa")
        self.execute('import "std:string" as s;print(s.trim(" a ")+s.trim(" b "));', "ab")
        self.execute('type T{x;}func g():T{return T("a");}print(g().x+g().x);', "aa")
        self.execute('''
            text="Ž"+"ivjo";
            assert(text=="Živjo");
            assert(text!="Živjo!");
            print($"{{{text}}} {2+3} {false} {0.25}");
        ''', "{Živjo} 5 false 0.25")
        self.execute('print($"a {$"z={3}"} {1 + °}° 2}");', "a z=3 3")
        self.execute((COMPILER / "examples/report.arcticc").read_bytes(), "Sensor: 21.75 C\n")

    def test_ir(self):
        result = pipe(self.compiler, b"if(false){print(9);}print(6 * 7);", "--emit-ir")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn(b"const  42  0", result.stdout)
        self.assertNotIn(b"const  9  0", result.stdout)
        self.assertNotIn(b"  mul  ", result.stdout)
        self.assertRegex(result.stdout, rb"folded 2  removed [1-9]\d*  peak 1")
        self.assertNotIn(b"\x00", result.stdout)

    def test_ir_rejects_bad_stack(self):
        source = (self.out / "compiler.arcticc").read_bytes()
        altered = source.replace(b"optimize();", b"optimize(); irOp[2] = 9;")
        invalid = self.put("invalid", self.compile(altered))
        result = pipe(invalid, b"print(1);")
        self.assertEqual(result.returncode, 1)
        self.assertIn(b"invalid IR stack", result.stderr)
        self.assertEqual(result.stdout, b"")

    def test_native_image(self):
        image = self.compile("")
        if SUFFIX:
            pos = struct.unpack_from("<I", image, 60)[0]
            self.assertEqual(image[pos:pos + 6], b"PE\0\0\x64\x86")
            self.assertEqual(image[pos + 24:pos + 26], b"\x0b\x02")
            self.assertIn(b"KERNEL32.dll\0", image)
        else:
            self.assertEqual(image[4:6], b"\x02\x01")
            self.assertEqual(image[16:20], b"\x02\x00\x3e\x00")
            count = struct.unpack_from("<H", image, 56)[0]
            segments = [struct.unpack_from("<II", image, 64 + i * 56) for i in range(count)]
            self.assertEqual(segments, [(1, 5), (1, 6), (0x6474e551, 6)])
        self.execute("", b"")

    def test_examples(self):
        for name, result in [("primes", "2\n3\n5\n7\n11\n13\n17\n19\n23\n29\n"),
                             ("pozdrav", "Živjo, ArcticC!\n6! = 720\n")]:
            with self.subTest(name=name):
                self.execute((COMPILER / "examples" / (name + ".arcticc")).read_bytes(), result)

    def test_command_line(self):
        version = (COMPILER / "VERSION").read_text(encoding="ascii").strip().encode()
        self.assertIn(b"ArcticC " + version, pipe(self.compiler, b"", "--version").stdout)
        usage = pipe(self.compiler, b"", "--help").stdout
        self.assertIn(b"\narcticc [--no-opt]", usage)
        self.assertIn(b"--check", usage)
        for args in [("--unknown",), ("--check", "--emit-ir"), ("-o",), ("--no-opt", "--no-opt"),
                     ("--help", "--check"), ("--check", "-o", "ignored"), ("",)]:
            with self.subTest(args=args):
                result = pipe(self.compiler, b"", *args)
                self.assertEqual(result.returncode, 1)
                self.assertEqual(result.stdout, b"")
                self.assertIn(b"line 0 - ", result.stderr)

    def test_named_files(self):
        source = self.work / "č š ž.arcticc"
        program = self.work / ("nov program" + SUFFIX)
        ir = self.work / "izpis.txt"
        source.write_bytes(b"print(6 * 7);")
        check = pipe(self.compiler, b"", "--check", source)
        self.assertEqual(check.returncode, 0, check.stderr)
        self.assertEqual(check.stdout, b"OK\n")
        result = pipe(self.compiler, b"", source, "-o", program)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout, b"")
        self.assertEqual(program.read_bytes(), self.compile(source.read_bytes()))
        self.assertEqual(pipe(program, b"").stdout, b"42")
        self.assertEqual(pipe(self.compiler, b"", "--emit-ir", source, "-o", ir).returncode, 0)
        self.assertIn(b"const  42", ir.read_bytes())
        original = program.read_bytes()
        for args in [(source,), (source, "-o", program), (source, "-o", source),
                     ("--check", self.work / "missing.arcticc")]:
            with self.subTest(args=args):
                result = pipe(self.compiler, b"", *args)
                self.assertEqual(result.returncode, 1)
                self.assertEqual(result.stdout, b"")
        self.assertEqual(program.read_bytes(), original)
        self.assertEqual(source.read_bytes(), b"print(6 * 7);")
        bad = self.work / "bad"
        self.assertEqual(pipe(self.compiler, b"x=true+1;", "-o", bad).returncode, 1)
        self.assertFalse(bad.exists())

    def test_numbers(self):
        self.execute('print(1+2*3); print(" "); print(-7/3); print(" "); print(-7%3);', "7 -2 -1")
        self.execute("x=2147483647+1;print(x*x);", "4611686018427387904")
        self.execute("x=2147483647+1;print(-x*x*2);", "-9223372036854775808")
        self.execute("x=10;print(x>3 and x>=10 and x<=10 and x!=8 and x<11);", "true")

    def test_optimization_equivalence(self):
        rng = random.Random(2020)
        statements, expected = [], []
        for i in range(500):
            x, y, z = (rng.randint(-60000, 60000) for _ in range(3))
            expr = f"({x} * {y} + {z})"
            value = x * y + z
            if i % 2:
                expr = f"({expr} < {x}) xor ({y} == {z})"
                value = (value < x) != (y == z)
            statements.append(f'print({expr});print("\\n");')
            expected.append(str(value).lower() + "\n")
        source = "\n".join(statements).encode()
        for flags in ([], ["--no-opt"]):
            result = pipe(self.compiler, source, *flags)
            self.assertEqual(result.returncode, 0, result.stderr)
            program = pipe(self.put("expressions", result.stdout), b"")
            self.assertEqual(program.returncode, 0, program.stderr)
            self.assertEqual(program.stdout, "".join(expected).encode())

    def test_utf8_and_string_interning(self):
        self.execute('° primer °\r\nprint("ž🙂\\n\\0");print("ž" == "ž");print("Ž" != "ž");',
                     "ž🙂\n\0truetrue")
        self.execute('a=textBytes("abc");a[0]=65;writeImage(a);print("abc");', "Abcabc")

    def test_scopes_and_forward_calls(self):
        self.execute("""g=21;print(sum(g, 2));
            func sum(a, b) {local product=a*b; if(true){ local product=false;print(product); }
                             return product;}""", "false42")
        self.execute("""func odd(i) { if(i==0){return false;} return even(i-1); }
            func even(i) { if(i==0){return true;} return odd(i-1); }
            print(odd(39));print(odd(100));""", "truefalse")
        self.execute("""func choose(flag){ if(flag){ x=1; }else{ x=2; }return x; }
            func view():void{print(choose(false));return;} view();""", "2")

    def test_boolean_control_flow(self):
        self.execute("""x=list();print(false and x[0]==0);print(true or 1/0==0);
            print(not false xor true and false);""", "falsetruetrue")
        self.execute("""count=0;func tick(){count=count+1;return true;}
            print(tick() xor tick());print(count);""", "false2")

    def test_loops(self):
        self.execute("""i=99;s=0;for(local i=0;i<8;i=i+1){
            if(i==2){continue;} if(i==5){break;} s=s+i;}print(s);print(i);""", "899")
        self.execute("""#jezik sl
            za(lokalno i=0;i<5;i=i+1){če(i==1){nadaljuj;}če(i==4){prekini;}izpiši(i);}""", "023")
        self.execute("""i=0;for(;;){i=i+1;while(true){break;}if(i==3){break;}}print(i);""", "3")

    def test_list_growth(self):
        self.execute("""xs=list();alias=xs;i=0;
            while(i<10000){push(xs,i);i=i+1;}
            alias[0]=42;print(xs[0]);print(" ");print(alias[9999]);print(" ");
            total=0;for(v : alias){total=total+v;}print(total);""", "42 9999 49995042")

    def test_binary_streams(self):
        echo = self.put("echo", self.compile("writeImage(readSource());"))
        data = bytes(range(256)) * 300
        for size in (0, 1, 8, 9, 24, 25, 56, 57, 4095, 4096, 4097, len(data)):
            with self.subTest(size=size):
                result = pipe(echo, data[:size])
                self.assertEqual(result.returncode, 0, result.stderr)
                self.assertEqual(result.stdout, data[:size])

    def test_runtime_traps(self):
        for code in ("x=list();print(x[0]);", "x=list();push(x,1);x[-1]=0;",
                     "print(5/0);", "print(1%0);", "x=2147483647+1;print(x*x*2/-1);",
                     "func deep(){return deep();}deep();", "x=list();push(x,256);writeImage(x);"):
            with self.subTest(code=code):
                result = pipe(self.put("trap", self.compile(code)), b"")
                self.assertEqual(result.returncode, 2)
                self.assertEqual(result.stderr, b"runtime error\n")
                self.assertEqual(result.stdout, b"")

    def test_diagnostics(self):
        cases = [
            ("print(0);\r\n° a\nb °\r\nprint(false+1);", 4, "type mismatch"),
            ("x=1;\r\nx=2;\r\nprint(y);", 3, "uninitialized variable"),
            ("print(2147483648);", 1, "out of range"),
            ("print(1.);", 1, "expected digit after decimal point"),
            ('print("no);', 1, "unterminated string"),
            ('print("\\q");', 1, "invalid string escape"),
            ("° unclosed", 1, "unterminated comment"),
            ("print(;", 1, "expected expression"),
            ("if(true){", 1, "expected '}'"),
            ("x=" + "(" * 60 + "1" + ")" * 60 + ";", 1, "nesting limit"),
            ("x=" + "1+" * 90 + "1;", 1, "expression nesting limit"),
            ("func f(x,x){}", 1, "duplicate local"),
            ("func f(){}func f(){}", 1, "duplicate"),
            ("func f(a:void){}", 1, "unsupported type"),
            ("func f(a){if(a){return 1;}}", 1, "missing return"),
            ("func f(): number {while(true){break;}}", 1, "missing return"),
            ("func f(){if(true){x=1;}return x;}", 1, "uninitialized"),
            ("func f(){return g();}func g(){return x;}\nf();x=1;", 2, "before global"),
            ("func f(){print(1);}x=f();", 1, "void expression"),
            ("func f(x){return x;}f(1);f(true);", 1, "type mismatch"),
            ("func f(x){return x;}f();", 1, "too few arguments"),
            ("f();", 1, "unknown function"),
            ("if(1){}", 1, "type mismatch"),
            ("return 0;", 1, "outside function"),
            ("break;", 1, "break outside loop"),
            ("continue;", 1, "continue outside loop"),
            ("x=list();push(x,true);", 1, "type mismatch"),
            ("x=list();print(x);", 1, "requires"),
            ("readSource(1);", 1, "too many arguments"),
            ("writeImage(1);", 1, "type mismatch"),
            ("type Point{x;x;}", 1, "duplicate record field"),
            ("type A{x;}type B{x;}local a:A=B(1);", 1, "type mismatch"),
            ("type A{x;}a=A(1);print(a.y);", 1, "unknown record field"),
            ("type A{x;}a=A(1);a.x=true;", 1, "type mismatch"),
            ('print($"abc}");', 1, "escape a literal closing brace"),
            ('print(' + '$"{' * 26 + '3' + '}"' * 26 + ');', 1, "interpolation nesting limit"),
            ("enum E {}", 1, "expected enum member"),
            ("enum E {A} enum E {B}", 1, "duplicate enum"),
            ("enum E {A,\n A}", 2, "duplicate enum member"),
            ("enum E {A, B=0}", 1, "duplicate enum value"),
            ("enum E {A=1.5}", 1, "integer enum value"),
            ("enum E {A=2147483647, B}", 1, "enum value out of range"),
            ("enum E {A=-2147483649}", 1, "out of range"),
            ("enum E {A} print(E.B);", 1, "unknown enum member"),
            ("enum E {A} E.A=1;", 1, "invalid assignment target"),
            ("enum E {A,B} switch(1){case E.A:}", 1, "missing enum cases"),
            ("enum E {A} switch(E.A){case E.A: case 0: default:}", 1, "duplicate case"),
            ("enum E {A} enum F {B} switch(E.A){case F.B: default:}", 1, "cannot mix enums"),
        ]
        for source, line, message in cases:
            with self.subTest(source=source):
                result = pipe(self.compiler, source.encode())
                self.assertEqual(result.returncode, 1, result.stderr)
                self.assertEqual(result.stdout, b"")
                self.assertTrue(result.stderr.startswith(f"line {line} - ".encode()), result.stderr)
                self.assertIn(message.encode(), result.stderr)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("out", type=Path, help="directory produced by bootstrap/build.py")
    Native.out = parser.parse_args().out.resolve()
    Native.compiler = Native.out / ("arcticc" + SUFFIX)
    unittest.main(argv=[sys.argv[0]], verbosity=2)
