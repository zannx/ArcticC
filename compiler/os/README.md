# Compile inside a diskless ArcticC kernel

This experiment runs the ArcticC 2 compiler as the sole program in a
32-bit Multiboot kernel built with ArcticC 1.6. QEMU boots without guest
disks, networking or a shared host directory. The host sends source over
COM1 **after** boot. The guest runs the lexer, parser, type checker, IR
passes and x86-64 backend, then returns an executable on COM1.

The kernel is separate from the installed ArcticC OS desktop. The output
runs on Linux or Windows x86-64. Packaging the compiler as an ArcticC OS
process, connecting it to the OS filesystem and targeting the OS loader
remain future work.

## Run

From the repository root, use Python 3, ArcticC 1.6, GCC with the
freestanding toolchain and QEMU with its i386 system emulator. If needed,
add `--arcticc PATH`, `--gcc PATH` and `--qemu PATH` to the guest commands.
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
python -B compiler/os/guest.py --self --compare artifacts/guest-reference/arcticc2
python -B compiler/os/test_guest.py --reference artifacts/guest-reference/arcticc2
```

On Windows x86-64 add `--target windows-x64` to the second command and use
`arcticc2.exe` for both reference paths. The test script invokes the trusted
native reference to compile the Slovenian example and the prime sieve. It
compares both programs and the compiler itself byte for byte with the guest
outputs and checks a deliberately invalid program's diagnostic line.

## Boundary and limits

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
