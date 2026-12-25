"""Build a freestanding ArcticC compiler kernel and pass one program over COM1."""
import argparse
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import threading

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "bootstrap"))
from build import source_bytes

MAX_SOURCE = 262144
TOKEN = re.compile(r'°[^°]*°|"(?:\\.|[^"\\])*"|[a-zA-Z_]\w*|[0-9]+|==|!=|<=|>=|\S')
CALLS = {"list": "guestList", "len": "guestRead", "push": "guestPush", "floor": "guestFloor"}
ESCAPES = {"\\": "\\", '"': '"', "'": "'", "n": "\n", "r": "\r", "t": "\t", "0": "\0", "e": "\x1b"}


def literal_tables(strings):
    # Only the compiler's own constant strings need this bridge. Guest input is
    # delivered after boot, so its strings go through the ordinary compiler.
    declarations = []
    fills = []
    matches = []
    for i, literal in enumerate(sorted(set(strings))):
        try:
            data = re.sub(r"\\(.)", lambda m: ESCAPES[m[1]], literal[1:-1]).encode("ascii")
        except KeyError as error:
            raise ValueError(f"unsupported escape in compiler literal {literal}") from error
        handle = f"guestLiteral{i}"
        declarations.append(f"{handle} = 0;")
        fills.append(f"{handle} = guestList();")
        fills.extend(f"guestPush({handle}, {value});" for value in data)
        matches.append(f"if (s == {literal}) {{ return {handle}; }}")
    return "\n".join(declarations + ["func guestFillLiterals() {"] + fills +
                     ["return 0;", "}", "func textBytes(s) {"] + matches +
                     ['return panic("nonliteral textBytes argument", 0);', "}"])


def lower(source):
    """Adapt compiler modules to 1.6's freestanding target, without parsing guest input."""
    tokens = [t for t in TOKEN.findall(source) if not t.startswith("°")]
    i = 0

    def rewrite(stop=None):
        nonlocal i
        out = []
        while i < len(tokens):
            token = tokens[i]
            i += 1
            if token == stop:
                return " ".join(out)
            if token == ":":
                if i == len(tokens) or tokens[i] not in ("number", "list", "string", "bool"):
                    raise ValueError("unexpected annotation in compiler")
                i += 1
                continue
            if token == "[":
                if not out or not out[-1].isidentifier():
                    raise ValueError("expected named list before '['")
                name = out.pop()
                index = rewrite("]")
                if i < len(tokens) and tokens[i] == "=":
                    i += 1
                    value = rewrite(";")
                    out.append(f"guestSet({name}, {index}, {value});\n")
                else:
                    out.append(f"guestGet({name}, {index})")
            elif token == "]":
                raise ValueError("unexpected ']' in compiler")
            elif i < len(tokens) and tokens[i] == "(":
                out.append(CALLS.get(token, token))
            else:
                out.append(token + ("\n" if token in (";", "{", "}") else ""))
        if stop:
            raise ValueError(f"expected {stop!r} in compiler")
        return " ".join(out)

    tables = literal_tables(t for t in tokens if t.startswith('"'))
    runtime = (HERE / "runtime.arcticc").read_text(encoding="utf-8")
    return f"{runtime}\n{tables}\n{rewrite()}\n"


def build(directory, source, arcticc, gcc):
    src = directory / "guest.arcticc"
    kernel = directory / "guest.bin"
    main = (HERE.parent / "main.arcticc").read_text(encoding="utf-8").strip() + "\n"
    text = source.decode("utf-8")
    if not text.rstrip().endswith(main.rstrip()):
        raise ValueError("the last compiler module must be main.arcticc")
    # In 1.6's Multiboot layout the top 528 bytes of the stack share a page
    # with the value and memory routines. Keep hot frames below that page so
    # writes don't repeatedly invalidate QEMU's translation of those routines.
    wrapped = text.rstrip()[:-len(main.rstrip())] + """
func guestEnter(depth) {
    if (depth > 0) { return guestEnter(depth - 1); }
    guestFillLiterals();
""" + main + """
    return 0;
}
guestEnter(64);
"""
    src.write_bytes(lower(wrapped).encode())
    command = ["dotnet", str(Path(arcticc).resolve())] if arcticc.lower().endswith(".dll") else [arcticc]
    command.extend(["compile", "--target", "freestanding", str(src)])
    if gcc:
        command.extend(["--gcc", gcc])
    subprocess.run(command + ["-o", str(kernel)], check=True)
    return kernel


def exchange(proc, payload):
    def send(data):
        proc.stdin.write(data)
        proc.stdin.flush()

    def header():
        line = proc.stdout.readline(1024).strip()
        if not line:
            line = proc.stdout.readline(1024).strip()
        if line.startswith(b"ERROR "):
            raise RuntimeError(line.decode("ascii", "replace"))
        return line

    if header() != b"READY":
        raise RuntimeError("guest did not become ready")
    send(f"{len(payload):06X}".encode())
    # Stay below the emulated UART FIFO threshold even for a slow guest.
    for i in range(0, len(payload), 4):
        if proc.stdout.read(1) != b">":
            raise RuntimeError(f"input interrupted at byte {i}")
        send(payload[i:i + 4].hex().upper().encode())

    line = header()
    if not re.fullmatch(rb"IMAGE [0-9]+", line):
        raise RuntimeError(f"invalid guest response {line!r}")
    size = int(line[6:])
    if not 64 <= size <= 16777216:
        raise RuntimeError(f"invalid guest output size {size}")
    image = bytes(map(int, proc.stdout.readline(size * 4 + 2).split()))
    if len(image) != size or header() != b"DONE" or proc.wait() != 33:
        raise RuntimeError("guest did not finish its image")
    return image


def check_target(image, windows):
    if windows:
        start = int.from_bytes(image[60:64], "little")
        if (image[:2] != b"MZ" or image[start:start + 6] != b"PE\0\0\x64\x86"
                or image[start + 24:start + 26] != b"\x0b\x02"):
            raise RuntimeError("expected a Windows x86-64 PE32+ image")
    elif image[:6] != b"\x7fELF\x02\x01" or image[18:20] != b"\x3e\x00":
        raise RuntimeError("expected a Linux x86-64 ELF image")


def run(qemu, kernel, payload, timeout):
    if len(payload) > MAX_SOURCE:
        raise ValueError(f"input exceeds {MAX_SOURCE} bytes")
    args = [qemu, "-machine", "pc,accel=tcg", "-m", "128M", "-no-user-config",
            "-nodefaults", "-display", "none", "-monitor", "none", "-serial", "stdio",
            "-nic", "none", "-no-reboot", "-device", "isa-debug-exit,iobase=0xf4,iosize=0x04",
            "-kernel", str(kernel)]
    with subprocess.Popen(args, stdin=subprocess.PIPE, stdout=subprocess.PIPE) as proc:
        timer = threading.Timer(timeout, proc.kill)
        timer.start()
        try:
            return exchange(proc, payload)
        except (RuntimeError, OSError) as exc:
            if not timer.is_alive():
                raise RuntimeError(f"guest exceeded {timeout} seconds") from exc
            raise
        finally:
            timer.cancel()
            if proc.poll() is None:
                proc.kill()


def options(description):
    parser = argparse.ArgumentParser(description=description)
    parser.add_argument("--arcticc", default="arcticc")
    parser.add_argument("--gcc", help="explicit GCC driver, otherwise let ArcticC select the toolchain")
    parser.add_argument("--qemu", default="qemu-system-i386")
    parser.add_argument("--timeout", type=int, default=120)
    return parser


def main():
    parser = options(__doc__)
    parser.add_argument("--target", choices=("linux-x64", "windows-x64"), default="linux-x64")
    inputs = parser.add_mutually_exclusive_group()
    inputs.add_argument("--source", type=Path)
    inputs.add_argument("--self", action="store_true", help="send the compiler source to the guest")
    parser.add_argument("--compare", type=Path, help="require byte-identical executable output")
    parser.add_argument("--output", type=Path, help="save a new file without overwriting existing files")
    args = parser.parse_args()
    windows = args.target == "windows-x64"
    core = source_bytes(windows=windows)
    payload = core if args.self else b"print(6 * 7);\n"
    if args.source:
        with args.source.open("rb") as source:
            payload = source.read(MAX_SOURCE + 1)
        if len(payload) > MAX_SOURCE:
            parser.error(f"input exceeds {MAX_SOURCE} bytes")
    with tempfile.TemporaryDirectory(prefix="arcticc-guest-") as directory:
        kernel = build(Path(directory), core, args.arcticc, args.gcc)
        image = run(args.qemu, kernel, payload, args.timeout)
    check_target(image, windows)
    print(f"QEMU guest compiled {len(payload)} bytes to {len(image)} bytes for {args.target}")
    if args.compare:
        if image != args.compare.read_bytes():
            raise RuntimeError("guest and reference images differ")
        print("Guest image matches reference byte for byte")
    if args.output:
        with args.output.open("xb") as output:
            output.write(image)


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, RuntimeError, subprocess.CalledProcessError) as error:
        sys.exit(str(error))
