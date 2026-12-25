# ArcticC 2.0.0 development compiler

ArcticC can compile its own compiler on x86-64 Windows and Linux. The
[entry point](main.arcticc), [command line](cli.arcticc), front end, code
generator and runtime emitters are written in ArcticC. The native executable
reads source files and produces an executable directly. It runs without a
C compiler, assembler, linker, Python or .NET.

This is a development build. Keep the 1.6 CLI for existing applications,
packages, the language server and targets outside the [subset](#language-subset).

## Build from a checkout

Run from the repository root with Python 3, GCC and the ArcticC 1.6 CLI on
`PATH`. On Linux use `python3` if `python` is unavailable. Use a fresh output
directory for each build.

```sh
python -B compiler/bootstrap/build.py --out artifacts/bootstrap
python -B compiler/tests/native.py artifacts/bootstrap
```

To start with the checked-out 1.6 toolchain instead of an installed CLI,
run `dotnet build ArcticC/ArcticC.csproj -c Release` and pass
`--arcticc ArcticC/bin/Release/net10.0/ArcticC.dll` to `build.py`. The
`--gcc` option accepts a full path, including a MinGW-w64 GCC on Windows.
A previous native build can replace both seed dependencies with
`--from-compiler PATH` if it understands the current compiler source.

## Compile a program and rebuild the compiler

Use a new name for each output. The native CLI refuses to replace a file.
These commands reproduce the compiler straight from the checked-out sources.

### Windows PowerShell

```powershell
$cc = ".\artifacts\bootstrap\arcticc2.exe"
& $cc --version
& $cc --check compiler\examples\pozdrav.arcticc
& $cc compiler\examples\pozdrav.arcticc -o pozdrav.exe
.\pozdrav.exe
& $cc --sources compiler\windows-x64.txt -o next.exe
(Get-FileHash $cc).Hash -eq (Get-FileHash .\next.exe).Hash
```

The [Slovenian example](examples/pozdrav.arcticc) prints `Živjo, ArcticC!`
and `6! = 720`. The last line should return `True`. Text output is UTF-8.
Use `-o` for binaries to avoid text conversion by older PowerShell versions.

### Linux x86-64

```sh
cc=./artifacts/bootstrap/arcticc2
"$cc" --check compiler/examples/primes.arcticc
"$cc" compiler/examples/primes.arcticc -o primes
./primes
"$cc" --sources compiler/linux-x64.txt -o next
cmp "$cc" ./next
```

The [prime sieve](examples/primes.arcticc) prints the ten primes up to 30,
one per line. A successful `cmp` exits silently.

### Cross-compilation

The build also creates `arcticc2-linux-x64.exe` on Windows and
`arcticc2-windows-x64` on Linux. A compiler runs on the system that built it.
Its platform module determines which executable format it emits. For example
the following Windows command produces a Linux compiler. Transfer it as
binary data and use `chmod +x` on Linux.

```powershell
.\artifacts\bootstrap\arcticc2-linux-x64.exe --sources compiler\linux-x64.txt -o linux-compiler
```

## CLI

| Invocation or option | Effect |
| --- | --- |
| `arcticc2 file.arcticc -o new-file` | Check, optimize, verify IR and generate a new executable |
| `--check` | Stop after IR verification and print `OK` |
| `--emit-ir` | Print instructions, operands, source lines, optimization counts and peak evaluation stack depth |
| `--no-opt` | Skip optimization and keep IR verification enabled |
| `--sources list.txt` | Combine the listed sources in order into a single unit |
| `--help` or `--version` | Show usage or development version |

With no input path the compiler reads standard input through EOF. With no
arguments it writes **raw executable bytes** to standard output. Diagnostics
go to standard error. A named source requires `-o` for executable output.
The destination is created after successful compilation. If a write fails,
a partial file can remain.

A [source list](linux-x64.txt) has one relative ASCII path per line,
using forward slashes and no dot-prefixed path components. The directory
containing the list may have Unicode characters. Paths are relative to that
directory. Each source contributes its contents followed by a newline.
Files share one namespace. Compiler diagnostics count lines in the combined
source. A missing file reports its line in the list. An optional `#jezik sl`
applies to the whole compilation unit and precedes all code.

## Eight development milestones

| Step | Implementation and evidence |
| --- | --- |
| 1. Lexing | [Byte scanner](lexer.arcticc) with line tracking, interned identifiers and decoded strings. Tests cover CRLF, escapes and Slovenian spellings. |
| 2. Parsing | [Precedence parser](parser.arcticc) builds indexed syntax trees and reports malformed expressions, blocks and nesting limits. |
| 3. Type checking | [Name and type resolution](check.arcticc) checks arity, scopes, initialization, return paths and transitive reads of globals at startup. |
| 4. Intermediate representation | The checker lowers to stack instructions. The [verifier](verify.arcticc) checks frames, calls, jump destinations and stack heights. [IR output](dump.arcticc) makes the result inspectable. |
| 5. Optimization | [Constant folding and unreachable instruction removal](optimize.arcticc) preserve runtime division traps. Tests compare optimized and unoptimized programs. |
| 6. Native code | [x86-64](x64.arcticc), [runtime](runtime.arcticc), [ELF64](elf.arcticc) and [PE32+](windows/pe.arcticc) produce runnable images with resolved references. |
| 7. Self-compilation | [Bootstrap](bootstrap/build.py) compares three generations. [Native tests](tests/native.py) rebuild directly from the source tree, remove the optimization pass and restore it. |
| 8. ArcticC OS preparation | A [dedicated Multiboot test kernel](os/README.md) compiles programs and the compiler itself in QEMU over a serial connection. Desktop integration remains open. |

## How to verify self-compilation

1. The 1.6 compiler checks the combined source with `--strict` and uses GCC
   to build a temporary seed. Only this step needs the [1.6 adapter](bootstrap/host.arcticc).
   The seed emits hex over 1.6's text channel. Python decodes the bytes.
2. The seed compiles the original source without the adapter to produce stage 1.
   Stage 1 compiles the same source to stage 2. Stage 2 builds `arcticc2`.
   The final binary repeats the compilation. The script compares the actual
   bytes after every generation and writes `SHA256SUMS` for later checks.
3. The native test suite also removes the call to `optimize()` in a temporary
   compiler. That compiler must generate different code for `2 * 3 * 7`.
   It rebuilds the optimizing compiler, which must regenerate the original
   byte-identical executable. A separate test corrupts an IR operation and
   requires the verifier to reject it before emitting any bytes.

## Language subset

- One type per variable and one signature per function, with optional
  annotations, forward calls, recursion, local scopes and global assignments.
  `if`, `else`, `while`, classic `for`, list iteration, `break`, `continue`,
  `return`, short-circuit `and` and `or`, eager Boolean `xor` and `not`.
- `number` is a signed 64-bit integer here. Literal magnitudes range from
  0 through 2147483647. Addition, subtraction and multiplication wrap.
  Integer division truncates toward zero. `floor` receives an integer, so
  `floor(-7 / 3)` yields `-2`. Division by zero and the signed division
  overflow case terminate with a runtime error.
- Booleans, immutable string literals, numeric lists and void functions.
  List elements share storage through a descriptor. Indices are checked.
  `list`, `push`, `len`, `print`, `izpiši` and `izpisi` are available.
  `print` accepts one scalar and adds no newline. The compiler also uses
  `panic`, `textBytes`, `readSource`, `writeImage`, `argsUnits`, `openInput`
  and `createOutput` for its runtime and command line.
- UTF-8 text, English keywords, a subset of Slovenian aliases under
  `#jezik sl` and identifiers containing `čšžČŠŽ`. Parse nesting is bounded
  at 48 and expression tree height at 80. The checker conservatively rejects
  reads in a loop step if the value could be uninitialized before the body.

## Remaining work

The 1.6 module resolver, package imports, full standard library, floating
point, general string operations, heterogeneous collections, user-defined
types, `switch`, debug metadata and other CPU targets still need work.
The runtime uses a fixed image address, a 256 MiB arena without reclamation
and a 4 MiB stack guard. Windows requires the requested allocation address
and uses Kernel32 and Shell32. Run trusted programs on a development system.

The QEMU guest is a separate 32-bit test kernel. An installed ArcticC OS
application still needs filesystem access, a process entry point and support
for the OS executable loader. No disk installation is required for the tests.
