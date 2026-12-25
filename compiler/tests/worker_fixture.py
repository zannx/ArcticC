"""Private temporary projects accessible without membership in Administrators."""
from contextlib import contextmanager
import csv
import os
from pathlib import Path
import subprocess
import tempfile


@contextmanager
def worker_directory():
    # On elevated Windows runners the owner of Python's 0700 directory can
    # be Administrators. OWNER RIGHTS then fails once ArcticC makes that
    # group deny-only. Give only the current user access to this new fixture
    # before creating any files. Keep the default integrity label so the
    # low-integrity worker still cannot write even with this explicit ACL.
    windows = os.name == 'nt'
    parent = os.environ.get('RUNNER_TEMP') if windows and os.environ.get('GITHUB_ACTIONS') == 'true' else None
    with tempfile.TemporaryDirectory(dir=parent) as directory:
        path = Path(directory)
        if windows:
            system = Path(os.environ['SystemRoot']) / 'System32'
            row = subprocess.check_output([system / 'whoami.exe', '/user', '/fo', 'csv', '/nh'])
            _, sid = next(csv.reader(row.decode('ascii', errors='replace').splitlines()))
            if not sid.startswith('S-1-') or not all(n.isdigit() for n in sid[2:].split('-')):
                raise ValueError('Expected the Windows test account SID')
            subprocess.run([system / 'icacls.exe', path, '/grant', f'*{sid}:(OI)(CI)M'],
                           check=True, stdout=subprocess.DEVNULL)
        yield path
