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
        self.build('x = 2;\ny = x + 3;\nprint(y);', '--backend', 'self', '--debug')
        self.assertEqual(b'', self.execute(b'5'))
        text = self.execute(b'5', b's\nl\nb 3\nc\nl\nc\n')
        for part in [b'main.arcticc:1:', b'main.arcticc:2:', b'main.arcticc:3:', b'x = 2', b'y = 5']:
            self.assertIn(part, text)

    def test_release_image_ignores_debug_switch(self):
        self.build('print(7 / 2);', '--backend', 'self')
        self.assertEqual(b'', self.execute(b'3.5', b'q\n'))


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--cli', type=Path, required=True)
    path = parser.parse_args().cli.resolve()
    cli = (['dotnet'] if path.suffix.lower() == '.dll' else []) + [str(path)]
    unittest.main(argv=[__file__])
