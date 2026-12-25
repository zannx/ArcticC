#!/usr/bin/env python3
"""Check switch dispatch and control flow in compiled ArcticC programs."""
import argparse
from pathlib import Path
import sys
import unittest

from arguments import NativeProgram, run


class Selection(NativeProgram):
    def test_switch_dispatch(self):
        source = """
            counter=0;
            func tick(n){counter=counter+1;return n;}
            switch(tick(2.0)) {
                default: print("no");
                case tick(1): print("no");
                case tick(2): print("first");fallthrough;
                case tick(3): print("next");
                case tick(4): print("no");
            }
            switch("a"+"b") {
                case "bc": print("no");
                default: print("no");
                case "ab": print("match");
            }
            switch(true) {
                default: print("fallback"); fallthrough;
                case false: print("done"); fallthrough;
            }
            print(counter);
        """
        for flags in ([], ["--no-opt"]):
            self.execute(source, "firstnextmatchfallbackdone3", *flags)

    def test_switch_inside_loop(self):
        self.execute("""
            for(i=0;i<4;i=i+1){
                switch(i){
                    case 0: continue;
                    case 1: while(true){if(i==1){fallthrough;}}
                    case 2: switch(i){case 2:print("two");break;default:print("one");}
                            break; print("no");
                    default: while(true){break;} print("three");
                }
                print(i);
            }
        """, "one1two2three3")

    def test_switch_assignment_and_returns(self):
        self.execute("""
            func test(x):string {
                switch (x) {case 1: fallthrough; case 2: return "a"; default: return "b";}
            }
            switch (1) {case 1: ok=test(1); break; default: ok=test(3);}
            print(ok,test(2),test(3));
        """, "a,a,b")
        self.execute('#jezik sl\nizberi(1){primer 1: izpiši(2); preidi; privzeto: izpiši(3); prekini;}', "23")

    def test_bad_switches(self):
        cases = [
            ("switch(1){}", "empty switch"),
            ("switch(1){print(1);}", "expected case or default"),
            ("switch(1){default:default:}", "duplicate default"),
            ("switch(1){case true:}", "type mismatch"),
            ("switch(1){case 1:x=1;}print(x);", "uninitialized variable"),
            ("switch(1){case 1:break;default:x=1;}print(x);", "uninitialized variable"),
            ("switch(1){case 1:continue;}", "continue outside loop"),
            ("fallthrough;", "fallthrough outside switch"),
            ("func f(x):number{switch(x){case 1:return 1;}}", "missing return"),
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
    Selection.compiler = parser.parse_args().out.resolve() / name
    unittest.main(argv=[sys.argv[0]], verbosity=2)
