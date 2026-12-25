# Compile inside ArcticC OS

## Desktop terminal and ArcticFS

Build an opt-in ArcticC OS 0.1.5 desktop image with the ArcticC compiler
in the terminal. Use a fresh checkout of the OS with its own pinned
toolchain, .NET 10, Python 3, the OS GCC toolchain and QEMU. Run these
commands from the ArcticC language repository. Choose a new output path.

~~~sh
git clone https://github.com/zannx/ArcticC-OS.git ../ArcticC-OS-compiler20
git -C ../ArcticC-OS-compiler20 checkout --detach 082640d60043af71b7b8fd301152e6a3a693a038
git -C ../ArcticC-OS-compiler20 submodule update --init toolchain/ArcticC
python -B compiler/os/desktop.py --project ../ArcticC-OS-compiler20 --output desktop.bin --demo-disk demo.img --gcc gcc
python -B compiler/os/test_desktop.py --project ../ArcticC-OS-compiler20 --image desktop.bin --qemu qemu-system-i386
~~~

The image builder stages the OS source, assets and toolchain in a temporary
directory. It adds terminal hooks only to the staged copy. The test boots
the graphical desktop in QEMU using a temporary ArcticFS v2 disk, opens
Terminal, checks valid and invalid files, builds a package, refuses a
duplicate save, and runs the program twice across a reboot. The test does
not access a physical disk or upgrade an installed system.

For interactive use, open the desktop in QEMU with the separate virtual
disk created by **--demo-disk**. The disk includes a source file named
**good** with a function, loop and condition.

~~~sh
qemu-system-i386 -machine pc,accel=tcg -m 128 -nic none -vga std -kernel desktop.bin -drive if=ide,format=raw,file=demo.img
~~~

Alternatively, on your own ArcticFS v2 virtual disk, use the desktop
text editor to save this smaller example as **good** in the root directory.

~~~arcticc
func times(n, m) { return n * m; }
print("answer ");
print(times(6, 7));
print("\n");
~~~

In Terminal, from the same directory, run

~~~text
arcticc check good
arcticc build good app.acapp
proc run app.acapp
~~~

The last command prints **answer 42**. The demo also prints **-42** and
**true**. Both compiler commands read the
live file and check whether it fits this target. Only build creates a new
file. An existing output is preserved. Edit the source and build under
another name to compare versions.

The compiler runs synchronously as a kernel extension. Use trusted local
sources in a virtual machine. Each command allocates and releases a 4 MiB
arena. It shares the compiler front end, optimizer and IR verifier with
the desktop CLI. The ArcticC backend in **acapp.arcticc** generates a
32-bit user process with OS write and exit calls. The OS fills the CRC
and validates the complete v1 package before saving.

This target accepts a single ArcticFS text record of up to 432 bytes.
It supports signed 32-bit integer arithmetic, booleans, string literals,
variables, functions, branches, loops and printing. Lists, records,
decimal literals, string operations, interpolation and host modules are outside this
target. Code and literals together must fit one 4096-byte page. The OS
allows 256 bytes per write, 1024 bytes total output and one stack page.
This compiler is for small terminal applications. Building the entire
compiler in the guest uses the separate diskless target below.

## Diskless compiler kernel

This experiment runs the ArcticC compiler as the sole program in a
32-bit Multiboot kernel built with ArcticC 1.6. QEMU boots without guest
disks, networking or a shared host directory. The host sends source over
COM1 **after** boot. The guest runs the lexer, parser, type checker, IR
passes and x86-64 backend, then returns an executable on COM1.

The output of this diskless target runs on Linux or Windows x86-64.

### Run

From the repository root, use Python 3, ArcticC 2.1, x86 GNU Binutils
(`as`, `objcopy` and `ld`) and QEMU with its i386 system emulator.
The guest builder lets the CLI select the toolchain. Pass `--gcc PATH`
to request a specific GCC driver. Use `--arcticc PATH` or `--qemu PATH`
to select the compiler or emulator explicitly.
The CLI path can also point to `ArcticC.dll` with `dotnet` available.

```sh
python -B compiler/os/guest.py
python -B compiler/os/guest.py --source compiler/examples/primes.arcticc --output primes.elf
python -B compiler/os/guest.py --target windows-x64 --source compiler/examples/pozdrav.arcticc --output pozdrav.exe
```

With no input option the guest compiles `print(6 * 7);`. The default target
is `linux-x64` even on Windows. The driver checks the output header and
only saves bytes when given a new `--output` path. It never runs those bytes.

## Compare with a native bootstrap

Use a fresh bootstrap directory and the same compiler sources for both
builds. For example, on Linux x86-64 with all tools on PATH run

```sh
python -B compiler/bootstrap/build.py --out artifacts/guest-reference
python -B compiler/os/guest.py --self --compare artifacts/guest-reference/arcticc
python -B compiler/os/test_guest.py --reference artifacts/guest-reference/arcticc
```

On Windows x86-64 add `--target windows-x64` to the second command and use
`arcticc.exe` for both reference paths. The test script invokes the trusted
native reference to compile the Slovenian example and the prime sieve. It
compares both programs and the compiler itself byte for byte with the guest
outputs and checks a deliberately invalid program's diagnostic line.

### Boundary and limits

- The host builds the kernel from the shared compiler modules. The 1.6
  freestanding target lacks native lists, so `guest.py` adapts named list
  operations to checked integer storage in `runtime.arcticc`, removes type
  annotations and prepares byte tables for the compiler's ASCII literals.
  The adapter only processes the compiler. Payloads, including the complete
  unadapted source selected by `--self`, travel to the guest as raw bytes
  encoded in hexadecimal.
- The guest uses signed 32-bit integers internally. Division truncates on
  this target. The shared core only needs floor for nonnegative quotients
  or exact integers. Each list contains numbers and a handle remains valid
  when a list grows.
- Each boot accepts one input of up to 256 KiB. QEMU provides 128 MiB of
  RAM. The guest arena holds 64 MiB with no reclamation, so a complex
  program can exhaust it before reaching the input cap. Deep recursion is
  subject to the 1.6 kernel's 64 KiB stack limit. The default guest timeout
  is 120 seconds and can be changed with `--timeout`.
