"""No external compiler needed for hosted debugging or incremental lowering."""
import argparse
import os
from pathlib import Path
import subprocess
import tempfile
import unittest


class HostedTools(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.source = self.root / 'main.arcticc'
        self.exe = self.root / ('example.exe' if os.name == 'nt' else 'example')
        self.env = os.environ.copy()
        self.env.pop('ARCTICC_DEBUG', None)

    def build(self, source, *flags):
        self.source.write_text(source, encoding='utf8')
        self.exe.unlink(missing_ok=True)
        result = subprocess.run([*cli, 'compile', self.source, '--verbose', *flags, '-o', self.exe],
                                capture_output=True, timeout=30, env=self.env)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn(b'Backend: self (hosted', result.stdout)
        return result.stdout

    def execute(self, expected, commands=None):
        env = self.env.copy()
        if commands is not None:
            env['ARCTICC_DEBUG'] = '1'
        result = subprocess.run([self.exe], input=commands or b'', capture_output=True, env=env, timeout=10)
        self.assertEqual((0, expected), (result.returncode, result.stdout), result.stderr)
        return result.stderr

    def test_change_one_body_and_update_literals(self):
        src = 'func compute(){ return 12; }\nprint(compute());'
        self.assertIn(b'lowered 2, reused 0', self.build(src, '--incremental'))
        first = self.exe.read_bytes()
        self.assertIn(b'lowered 0, reused 2', self.build(src, '--incremental'))
        self.assertEqual(first, self.exe.read_bytes())
        self.execute(b'12')
        # A literal table update alone does not require new instructions.
        self.assertIn(b'reused 2', self.build(src.replace('12', '14'), '--incremental'))
        self.execute(b'14')
        changed = src.replace('12', '19 + 3')
        self.assertIn(b'lowered 1, reused 1', self.build(changed, '--backend', 'self', '--incremental', '--debug'))
        self.execute(b'22')

    def test_line_debugging(self):
        self.assertIn(b'Code: x64 AOT', self.build('x = 2;\ny = x + 3;\nprint(y);', '--debug'))
        self.assertEqual(self.exe.read_bytes()[-8:], b'AC64A00D')
        self.assertEqual(b'', self.execute(b'5'))
        text = self.execute(b'5', b's\nl\nb 3\nc\nl\nc\n')
        for part in [b'main.arcticc:1:', b'main.arcticc:2:', b'main.arcticc:3:', b'x = 2', b'y = 5']:
            self.assertIn(part, text)

    def test_release_image_ignores_debug_switch(self):
        self.build('print(7 / 2);', '--backend', 'self')
        self.assertEqual(b'', self.execute(b'3.5', b'q\n'))

    def test_breakpoint_on_jump(self):
        for backend in ('aot', 'bytecode'):
            self.build('x=0;\nwhile(x<2){\n break;\n}\nprint(x);', '--backend', backend, '--debug')
            self.assertIn(b'main.arcticc:3:', self.execute(b'0', b'b 3\nc\nc\n'))

    def test_step_over_finish_and_file_breakpoints(self):
        (self.root / 'math.arcticc').write_text(
            'export func twice(x){\n y=x+x;\n return y;\n}', encoding='utf8')
        src = 'import "./math.arcticc" as m;\na=m.twice(2);\na=m.twice(a);\nprint(a);'
        for backend in ('aot', 'bytecode'):
            self.build(src, '--backend', backend, '--debug')
            log = self.execute(b'8', b'b main.arcticc:2\nc\nb 0\nn\nc\n')
            self.assertIn(b'main.arcticc:3:', log)
            self.assertNotIn(b'math.arcticc:2:', log)
            log = self.execute(b'8', b'b unknown:2\nb math.arcticc:2\nb math.arcticc:2\n'
                                     b'b 4\nb\nc\nf\nc\nc\nb 0\nb\nc\n')
            self.assertIn(b'Unknown source file.', log)
            self.assertIn(b'Breakpoints: 2', log)
            self.assertIn(b'Breakpoints: 0', log)
            self.assertEqual(log.count(b'math.arcticc:2:'), 2)
            self.assertIn(b'main.arcticc:2:', log)
            self.assertIn(b'main.arcticc:4:', log)

    def test_native_section_and_linked_code(self):
        src = 'func f(a){ return a/2; }\nx=0; while(x<8){ x=x+1; } print(f(x));'
        self.assertIn(b'Code: x64 AOT', self.build(src, '--backend', 'aot'))
        native = self.exe.read_bytes()
        self.assertEqual(native[-8:], b'AC64A001')
        marker = b'ArcticC-aot-x641'
        start = native.index(marker) + len(marker)
        # Native entry, real x64 control flow, no instruction stream after
        # the metadata. Both block declarations refer to the executable section.
        self.assertEqual(native[start:start + 4], bytes.fromhex('f3 0f 1e fa'))
        import struct
        count, *blocks = struct.unpack('<11I', native[-56:-12])
        self.assertEqual(count, 2)
        for offset in [0, 5]:
            first, last = blocks[offset+3:offset+5]
            self.assertLess(first, last)
            self.assertLessEqual(last, 524288)
            self.assertEqual(native[start+first:start+first+4], bytes.fromhex('f3 0f 1e fa'))
        self.assertIn(b'\x85\xc0\x0f\x85', native[start:start+blocks[4]])
        self.execute(b'4')
        self.assertIn(b'bytecode (requested)', self.build(src, '--backend', 'bytecode'))
        fallback = self.exe.read_bytes()
        self.assertEqual(fallback[-8:], b'ACBC0001')
        self.assertEqual(fallback[start:start+524288], b'\xcc' * 524288)
        self.execute(b'4')

    def test_native_overflow_is_explicit_in_aot_mode(self):
        source = 'x=0;\n' + 'x=x+1;\n' * 5000 + 'print(x/2);'
        self.assertIn(b'Code: bytecode (AOT section', self.build(source))
        self.execute(b'2500')
        target = self.root / 'too-large.exe'
        result = subprocess.run([*cli, 'compile', self.source, '--backend', 'aot', '-o', target],
                                capture_output=True, timeout=30, env=self.env)
        self.assertEqual(result.returncode, 2, result.stderr)
        self.assertIn(b'exceeds its capacity', result.stderr)
        self.assertFalse(target.exists())


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--cli', type=Path, required=True)
    path = parser.parse_args().cli.resolve()
    cli = (['dotnet'] if path.suffix.lower() == '.dll' else []) + [str(path)]
    unittest.main(argv=[__file__])
