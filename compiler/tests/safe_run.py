"""Exercise the actual parent/child boundary in a built ArcticC distribution."""
import argparse
from http.server import BaseHTTPRequestHandler, HTTPServer
import os
from pathlib import Path
import subprocess
import tempfile
import threading
import unittest


def launch(binary, args, data=b''):
    cmd = (['dotnet'] if binary.suffix.lower() == '.dll' else []) + [str(binary)]
    return subprocess.run(cmd + list(args), capture_output=True, input=data, timeout=20)


class SafeRun(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name) / 'project space'
        self.root.mkdir()
        self.source = self.root / 'main.arcticc'
        self.marker = self.root / 'marker'

    def execute(self, source, *flags, check=False, data=b'', args=()):
        self.source.write_text(source, encoding='utf-8')
        return launch(cli, ['check' if check else 'run', '--safe', str(self.root), *flags, '--', *args], data)

    def test_io(self):
        result = self.execute('print(args()[0]); print(readLine());', data='Živjo\n'.encode(), args=['--allow-network'])
        self.assertEqual((0, '--allow-networkŽivjo'.encode()), (result.returncode, result.stdout), result.stderr)
        result = self.execute('print(readLine());', data=b'\x1b[0m\n')
        self.assertEqual((0, '�[0m'.encode()), (result.returncode, result.stdout), result.stderr)

    def test_explicit_network_permission(self):
        hits = []

        class Handler(BaseHTTPRequestHandler):
            def do_GET(self):
                hits.append(self.path)
                self.send_response(200)
                self.end_headers()
                self.wfile.write(b'ok')

            def log_message(self, *args):
                pass

        with HTTPServer(('127.0.0.1', 0), Handler) as http:
            src = ('import "std:http" as h; answer = h.get("http://127.0.0.1:' +
                   str(http.server_port) + '/safe"); print(answer.body);')
            server = threading.Thread(target=http.serve_forever, daemon=True)
            server.start()
            try:
                self.assertEqual(1, self.execute(src).returncode)
                self.assertFalse(hits)
                result = self.execute(src, '--allow-network')
                self.assertEqual((0, b'ok'), (result.returncode, result.stdout), result.stderr)
                self.assertEqual(['/safe'], hits)
            finally:
                http.shutdown()
                server.join()

    def test_preflight(self):
        src = 'import "std:fs" as files; print("entered"); files.writeText("marker","ok");'
        for check in [False, True]:
            denied = self.execute(src, check=check)
            self.assertEqual((1, b''), (denied.returncode, denied.stdout), denied.stderr)
            self.assertIn(b'--allow-write', denied.stderr)
        checked = self.execute(src, '--allow-write', check=True)
        self.assertIn(b'preflight OK', checked.stdout, checked.stderr)
        self.assertFalse(self.marker.exists())
        result = self.execute(src, '--allow-write')
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual('ok', self.marker.read_text())

    def test_network_and_databases(self):
        src = 'import "std:http" as client; print("entered"); client.get("http://127.0.0.1:1",200);'
        denied = self.execute(src)
        self.assertEqual((1, b''), (denied.returncode, denied.stdout), denied.stderr)
        self.assertIn(b'--allow-network', denied.stderr)
        checked = self.execute(src, '--allow-network', check=True)
        self.assertIn(b'preflight OK', checked.stdout, checked.stderr)
        sql = self.execute('import "std:sqlite" as db; print("entered"); db.query("marker","SELECT 1", []);',
                           '--allow-write', '--allow-network')
        self.assertIn(b'SQLite', sql.stderr)
        self.assertEqual(b'', sql.stdout)
        self.assertFalse(self.marker.exists())

    def test_dynamic_paths_and_modules(self):
        src = 'import "std:fs" as fs; fs.writeText(args()[0], "no");'
        result = self.execute(src, '--allow-write', args=['../outside'])
        self.assertEqual(1, result.returncode, result.stderr)
        self.assertFalse((self.root.parent / 'outside').exists())
        (self.root / 'module.arcticc').write_text('export func go(){ __fs_writeText("marker", "no"); }')
        result = self.execute('import "module.arcticc" as m; print("entered"); m.go();')
        self.assertEqual((1, b''), (result.returncode, result.stdout), result.stderr)
        self.assertIn(b'--allow-write', result.stderr)

    def test_bad_options(self):
        for flags in [['--memory-mb', '0'], ['--allow-all'], ['--timeout', '1', '--timeout', '2']]:
            self.assertEqual(2, self.execute('print("unexpected");', *flags).returncode)

    def test_budgets(self):
        for flags, kind in [(['--timeout', '1'], b'Wall-clock'), (['--cpu-seconds', '1', '--timeout', '15'], b'CPU')]:
            result = self.execute('while (true) { x = 1; }', *flags)
            self.assertEqual(124, result.returncode, result.stderr)
            self.assertIn(kind, result.stderr)
        result = self.execute('s = "abc"; i = 0; while (i < 20) { s = s + s; i = i + 1; } print(s);')
        self.assertEqual(124, result.returncode, result.stderr)
        self.assertLessEqual(len(result.stdout), 1024 * 1024)
        self.assertIn(b'Output', result.stderr)

    def test_memory(self):
        result = self.execute('s = "abc"; while (true) { s = s + s; }', '--memory-mb', '128')
        self.assertEqual(124, result.returncode, result.stderr)
        self.assertRegex(result.stderr.lower(), b'memory|resource limit')

    @unittest.skipUnless(os.name == 'nt', 'Windows editor')
    def test_editor(self):
        if not ide:
            self.skipTest('specify --ide to test the editor worker')
        for src, status in [('print("ok");', 0), ('__fs_writeText("marker","stop");', 1)]:
            data = (str(len(src)) + '\n' + src).encode()
            result = launch(ide, ['--safe-editor-worker', str(self.root), str(self.source)], data)
            self.assertEqual(status, result.returncode, result.stderr)
            self.assertFalse(self.marker.exists())


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--cli', type=Path, required=True)
    parser.add_argument('--ide', type=Path)
    options = parser.parse_args()
    cli, ide = options.cli.resolve(), options.ide
    unittest.main(argv=[__file__])
