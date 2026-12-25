"""Exercise the compiler via the graphical terminal, on a fresh scratch disk."""
import argparse
from contextlib import contextmanager, suppress
from pathlib import Path
import runpy
import subprocess
import tempfile
import time

from desktop import seed_disk


@contextmanager
def boot(args, folder, disk):
    base = runpy.run_path(str(args.project / "scripts/Test-ArcticC-UefiInstall.py"))["Guest"]

    class Guest(base):
        def enter_command(self, command):
            keys = {" ": "spc", ".": "dot", "\n": "ret", "y": "z", "z": "y"}
            for c in command + "\n":
                self.execute("send-key", {"keys": [{"type": "qcode", "data": keys.get(c, c)}],
                                          "hold-time": 44})
                time.sleep(0.09)

    serial = folder / "serial.log"
    command = [args.qemu, "-machine", "pc,accel=tcg", "-m", "128", "-no-user-config",
               "-nodefaults", "-nic", "none", "-display", "none", "-monitor", "none", "-qmp", "stdio",
               "-serial", f"file:{serial.as_posix()}", "-device", "VGA,xres=1024,yres=768",
               "-no-reboot", "-kernel", args.image, "-drive", f"if=ide,format=raw,file={disk.as_posix()}"]
    with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                          text=True, encoding="utf-8") as process:
        guest = Guest(process, serial)
        try:
            guest.execute("qmp_capabilities")
            guest.wait_serial(b"GUI ready", 0, 40)
            guest.click_from_center(1024, 768, 218, 746)
            time.sleep(0.3)
            yield guest
        except Exception:
            print(guest.read_serial()[-1100:])
            raise
        finally:
            with suppress(Exception):
                guest.execute("quit")
                process.wait(timeout=3)
            if process.poll() is None:
                process.kill()


def expect(guest, command, *messages):
    trace = guest.terminal(command, timeout=30)
    if not all(message in trace for message in messages):
        raise RuntimeError(f"Unexpected result of {command!r}: {trace!r}")
    print(command, *messages, sep="\n  ", flush=True)


def check(args):
    with tempfile.TemporaryDirectory(prefix="arcticc-desktop-test-") as directory:
        folder = Path(directory)
        disk = folder / "scratch.img"
        seed_disk(disk, [(b"/bad", b'\nprint(7 + false);'), (b"/lists", b'a=list(); print(len(a));')])
        launch = ("proc run app.acapp", "answer 42", "-42", "true", "Process 1 exited with status 0.")
        with boot(args, folder, disk) as guest:
            expect(guest, "arcticc2 check good", "ArcticC 2 check OK")
            expect(guest, "arcticc2 build bad app.acapp", "ArcticC 2 line 2 - type mismatch")
            expect(guest, "arcticc2 check lists",
                   "ArcticC 2 line 1 - operation unavailable for ArcticC OS applications")
            expect(guest, "arcticc2 build good app.acapp", "ArcticC 2 saved .acapp")
            expect(guest, "arcticc2 build good app.acapp", "ArcticC 2 output already exists.")
            expect(guest, *launch)
        reboot = folder / "reboot"
        reboot.mkdir()
        with boot(args, reboot, disk) as guest:
            expect(guest, *launch)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--project", type=Path, required=True)
    parser.add_argument("--image", type=Path, required=True)
    parser.add_argument("--qemu", required=True)
    check(parser.parse_args())
