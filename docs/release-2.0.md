# ArcticC 2.0.0

ArcticC can now compile its own compiler. The Windows and Linux x86-64
packages include the compiler, its source, the cross-compiler, examples,
libraries, documentation, a browser kit, and the VS Code extension. Windows
also includes the desktop IDE. Use `SHA256SUMS` to check downloads before
extracting them into an empty directory.

## Run a first program

From the extracted package directory in Windows PowerShell, run

~~~powershell
.\arcticc2.exe compiler\examples\report.arcticc -o report.exe
.\report.exe
.\arcticc2.exe --sources compiler\windows-x64.txt -o rebuilt.exe
(Get-FileHash .\arcticc2.exe).Hash -eq (Get-FileHash .\rebuilt.exe).Hash
~~~

On Linux x86-64 run

~~~sh
./arcticc2 compiler/examples/report.arcticc -o report
./report
./arcticc2 --sources compiler/linux-x64.txt -o rebuilt
cmp ./arcticc2 ./rebuilt
~~~

Both examples print `Sensor: 21.75 C`. The rebuilt compiler should match
byte for byte. Choose a new output name for another build. These steps
require only the standalone compiler and the included source files.

## Choose a compiler

| Task | Command in a shell with the tools on PATH |
| --- | --- |
| Run a program with the full standard library | `arcticc run Examples/typed.arcticc` |
| Check a file with the compiler written in ArcticC | `arcticc selfhost --check Examples/typed.arcticc` |
| Generate machine code directly | `arcticc compile --backend self Examples/typed.arcticc -o sample.exe` |
| Inspect the verified intermediate program | `arcticc2 --emit-ir Examples/typed.arcticc` |

The managed CLI uses .NET 10. Run `.\ArcticC.exe` on Windows or
`./arcticc` on Linux from an extracted package. The Windows IDE
`ArcticC.Ide.exe` needs the .NET 10 Windows Desktop Runtime. The local
NuGet tool includes both native compilers. With the .NET 10 SDK, install
it into an empty directory from the directory containing the release files.

~~~sh
dotnet tool install ArcticC --tool-path ./tools --source . --version 2.0.0
~~~

The C# interpreter, project tools, IDE, language server, browser runtime and
GCC backend continue to support the existing language. Native compilation
is explicit. The [native subset](../compiler/README.md#language-subset)
includes modules, typed records, named and default arguments, interpolation,
decimal arithmetic, numeric lists and switch statements. Five standard
modules have selected native functions. Two integer operands give integer
division. Use the managed tools for the rest of the library, generic
collections, package imports, debugging and full 1.x numerical behavior.

## Build and verify a release

Build the [compiler](../compiler/README.md#build-from-a-checkout) on
both systems in separate directories. Run `python -B compiler/tests/run.py
artifacts/bootstrap` on each host. Each build checks three generations.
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
