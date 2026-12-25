# ArcticC 2.0.0

ArcticC can now compile its own compiler. The Windows and Linux x86-64
packages include the compiler, its source, the cross-compiler, examples,
libraries, documentation, a browser kit, and the VS Code extension. Windows
also includes the desktop IDE. Use `SHA256SUMS` to check downloads before
extracting them into an empty directory.

## Run a first program

From the extracted package directory in Windows PowerShell, run

~~~powershell
.\arcticc.exe compile Examples\typed.arcticc -o sample.exe --verbose
.\sample.exe
.\arcticc.exe selfhost --sources compiler\windows-x64.txt -o rebuilt.exe
(Get-FileHash .\native\arcticc.exe).Hash -eq (Get-FileHash .\rebuilt.exe).Hash
~~~

On Linux x86-64 run

~~~sh
./arcticc compile Examples/typed.arcticc -o sample --verbose
./sample
./arcticc selfhost --sources compiler/linux-x64.txt -o rebuilt
cmp ./native/arcticc ./rebuilt
~~~

Both programs print `22 C`. The rebuilt compiler should match byte for byte.
Choose a new output name for another build. The full CLI uses .NET 10.
The [standalone compiler](../compiler/README.md) in `native/` can rebuild
itself without .NET or GCC.

## Choose a compiler

| Task | Command in a shell with the tools on PATH |
| --- | --- |
| Run a program with the full standard library | `arcticc run Examples/typed.arcticc` |
| Compile with automatic selection and show the backend | `arcticc compile Examples/typed.arcticc --verbose` |
| Require the compatibility backend | `arcticc compile --backend gcc Examples/typed.arcticc` |
| Check a file with the compiler written in ArcticC | `arcticc selfhost --check Examples/typed.arcticc` |
| Require the bundled compiler without GCC | `arcticc compile --backend self Examples/workers.arcticc -o sample.exe` |
| Inspect the verified intermediate program | `arcticc selfhost --emit-ir Examples/typed.arcticc` |

Run `.\arcticc.exe` on Windows or
`./arcticc` on Linux from an extracted package. The Windows IDE
`ArcticC.Ide.exe` needs the .NET 10 Windows Desktop Runtime. The local
NuGet tool includes both native compilers. With the .NET 10 SDK, install
it into an empty directory from the directory containing the release files.

~~~sh
dotnet tool install ArcticC --tool-path ./tools --source . --version 2.0.0
~~~

`arcticc compile` defaults to `--backend auto`. Release builds in the IDE
use the same selection. Windows and Linux x86-64 packages include two
compilation paths. Use `--verbose` to see which handled your program.

* `Backend: self` emits x86-64 machine code directly for compact programs.
* `Backend: self (hosted)` uses the managed front end, the
  [ArcticC bytecode compiler](../compiler/hosted/lower.arcticc) and a prebuilt
  native runtime. This supports fractional division, wide arithmetic, modules,
  packages, dynamic collections, workers and standard libraries. It creates a
  single executable without invoking GCC. Linux executables using HTTP or
  cryptography require libcurl and libcrypto at runtime.

`--backend self` accepts both paths and refuses a GCC fallback. Both automatic
and forced self builds now compute `7 / 2` as `3.5`. Forced self also reports
incompatible literal operands during compilation. `arcticc selfhost` exposes
the narrower [bootstrap compiler](../compiler/README.md#language-subset)
with integer division and fixed-point decimals.

Debug, incremental, freestanding and other architecture builds still require
a compatible GCC toolchain. `--gcc` and `--backend gcc` select it explicitly.
Source builds with missing assets may also use GCC in automatic mode.
I/O errors and compiler crashes stop the build. `arcticc run` continues to
use the interpreter.

## Build and verify a release

Build the [compiler](../compiler/README.md#build-from-a-checkout) on
both systems in separate directories. Run `python -B compiler/tests/run.py
artifacts/bootstrap` on each host. Each build checks three generations.
Then run `python -B compiler/hosted/build.py --out artifacts/bootstrap`
on each system. Keep the generated runtime checksums with those files.
[QEMU tests](../compiler/os/README.md) independently compare generated
executable bytes and run a small program on a virtual ArcticC OS desktop.
The optional desktop image uses a separate 32-bit target and its own OS
source tree. No system upgrade is part of the CLI distribution.

To package a committed revision, place both verified bootstrap directories
on Windows. Install Git, Python 3.10+, the .NET 10 SDK with browser build
support, Node.js and npm. From the repository root run

~~~powershell
python -B scripts/release.py --windows artifacts/windows --linux artifacts/linux --out artifacts/distribution
~~~

The script uses a clean archive of HEAD. It verifies both compiler sources
and rebuilds both targets, packs the CLI with native resources, builds the
playground, verifies its downloads and packages the VS Code extension.
The `assets` directory contains the distributions, tool package, source
archive, editor extension, browser kit and checksums. The `web` directory
contains a local static build. Publishing is a separate step.
