"""Compare a diskless QEMU compiler kernel with a trusted native bootstrap build."""
from pathlib import Path
import subprocess
import sys
import tempfile

import guest


def main():
    parser = guest.options(__doc__)
    parser.add_argument("--reference", type=Path, required=True, help="trusted host arcticc2 executable")
    args = parser.parse_args()
    windows = sys.platform == "win32"
    core = guest.source_bytes(windows=windows)
    reference = args.reference.resolve(strict=True)
    guest.check_target(reference.read_bytes(), windows)
    examples = guest.HERE.parent / "examples"
    with tempfile.TemporaryDirectory(prefix="arcticc-guest-test-") as directory:
        kernel = guest.build(Path(directory), core, args.arcticc, args.gcc)

        def compile_in_guest(source):
            return guest.run(args.qemu, kernel, source, args.timeout)

        # The test never executes the bytes received over COM1.
        for name in ("pozdrav.arcticc", "primes.arcticc", "compiler"):
            if name == "compiler":
                source, expected = core, reference.read_bytes()
            else:
                source = (examples / name).read_bytes()
                expected = subprocess.run([reference], input=source, stdout=subprocess.PIPE,
                                          check=True, timeout=args.timeout).stdout
            actual = compile_in_guest(source)
            guest.check_target(actual, windows)
            if actual != expected:
                raise RuntimeError(f"{name} produced different guest and host images")
            print(f"{name} matched all {len(expected)} bytes", flush=True)

        try:
            compile_in_guest(b"\nprint(7 + false);\n")
        except RuntimeError as error:
            if str(error) != "ERROR 2 type mismatch":
                raise
            print("Guest correctly rejected a type error on line 2")
        else:
            raise RuntimeError("guest accepted an invalid addition")


if __name__ == "__main__":
    try:
        main()
    except (OSError, RuntimeError, ValueError, subprocess.SubprocessError) as error:
        sys.exit(str(error))
