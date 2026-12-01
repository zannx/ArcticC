# ArcticC

[![CI](https://github.com/zannx/ArcticC/actions/workflows/ci.yml/badge.svg)](https://github.com/zannx/ArcticC/actions/workflows/ci.yml)
[![CodeQL](https://github.com/zannx/ArcticC/actions/workflows/codeql.yml/badge.svg)](https://github.com/zannx/ArcticC/actions/workflows/codeql.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

ArcticC is a small, experimental programming language with an interpreter and
a native compiler written in C#. Source files use the `.arcticc` extension.

The project is in alpha. Its deliberately small language currently includes:

- decimal, Boolean, string, character, and `null` values, plus mutable arrays,
  growable lists, dictionaries, and instances of user-defined types;
- Unicode identifiers and assignment-based variables;
- arithmetic, string concatenation, numeric string conversions, and strict
  logical expressions with `and`, `or`, `not`, and `xor`;
- `if`/`else if`/`else`, `while`/`for` with `break` and `continue`, and
  `switch` with explicit `fallthrough`;
- functions, numeric math built-ins, and a bounded `sleep` built-in;
- console input with `preberi()`, output with `izpisi(value)`, and command-line
  arguments with `args()`;
- top-level source imports with optional namespaces and bundled libraries
  for math, strings, and text files;
- project dependencies, a test runner, and a source formatter;
- native executable compilation through a trusted GCC toolchain;
- a REPL plus commands for running and inspecting source files.

See the [language reference](docs/language-reference.md) for the exact supported
syntax and runtime rules.

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

The repository's `global.json` selects the expected SDK feature band while
allowing compatible .NET 10 feature-band roll-forward.

## Quick start

~~~console
git clone https://github.com/zannx/ArcticC.git
cd ArcticC
dotnet restore ArcticC.sln
dotnet build ArcticC.sln --configuration Release
dotnet run --project ArcticC --configuration Release --no-build -- run Examples/hello.arcticc
~~~

Expected output:

~~~text
Hello, world!
~~~

A minimal ArcticC program looks like this:

~~~arcticc
func greet(name) {
    izpisi("Hello, ");
    izpisi(name);
    izpisi("\n");
}

greet("ArcticC");
~~~

## Project tools

An `arcticc.json` manifest maps dependency names to local `.arcticc` files.
Import one with `import "dep:scores" as scores;`. Test scripts can use
`assert(condition)`, and `fmt --check` checks source formatting in automation.
[Example project](Examples/project-tools/arcticc.json)

~~~powershell
dotnet run --project ArcticC -c Release -- run Examples/project-tools/main.arcticc
dotnet run --project ArcticC -c Release -- test Examples/project-tools/tests
dotnet run --project ArcticC -c Release -- fmt --check Examples/project-tools
~~~

## Control-flow example

`Examples/control-flow.arcticc` demonstrates `for`, `break`, `continue`,
`else if`, `switch`, word-form logical operators, and `null`:

~~~console
dotnet run --project ArcticC -c Release -- run Examples/control-flow.arcticc
~~~

Expected output:

~~~text
for: 0 1 3 4 5 6
grade: B
switch: two
logic: ready, exclusive, clear
optional: null
~~~

## Bundled math library

Import `std:math` to use ArcticC functions such as `clamp`, `lerp`, and angle
conversion without installing another file. The library is bundled in both the
application and .NET tool package:

~~~console
dotnet run --project ArcticC -c Release -- run Examples/math-library.arcticc
~~~

Expected output:

~~~text
clamp(12, 10, 0) = 10
lerp(10, 20, 0.25) = 12.50
sin(90 degrees) = 1
~~~

See the [language reference](docs/language-reference.md#bundled-math-library)
for the complete API and import behavior.

## Arrays, types, and namespaces

This example stores `Point` instances in an array, updates a field, and calls
`math.clamp` through an import alias. Its `switch` uses `fallthrough;` to run a
second arm. [Source](Examples/language-features.arcticc)

~~~powershell
dotnet run --project ArcticC -c Release -- run Examples/language-features.arcticc
~~~

~~~text
Tocki: 2
A: 1, 5
B: 7, 3
~~~

## Growable lists and dictionaries

`list()` creates a sequence that grows with `push`. `dict()` maps string keys
to values. This example keeps player names in a list and looks up their scores
in a dictionary. [Example source](Examples/collections.arcticc)

~~~powershell
dotnet run --project ArcticC -c Release -- run Examples/collections.arcticc
~~~

## Animated ASCII donut

`Examples/donut.arcticc` is an original ArcticC example that combines loops,
math built-ins, ANSI escape sequences, and terminal output to render a 20-frame
rotating ASCII donut:

~~~console
dotnet run --project ArcticC -c Release -- run Examples/donut.arcticc
~~~

Run it in an ANSI-compatible terminal at least 56 columns by 25 rows. The
bundled `donut(20);` call ends after 20 frames; press Ctrl+C to interrupt it
sooner.

## Interactive tic-tac-toe

Two players take turns choosing a free square from `1` to `9`. Enter `q` to
quit. The game loads scores when it starts and saves them after a win or a
draw. Pass a score file as the first argument, or use the default
`tic-tac-toe-results.txt` in the current directory. The file stores three
comma-separated counts for X wins, O wins, and draws. [Game source](Examples/tic-tac-toe.arcticc)

~~~powershell
$scores = Join-Path $env:LOCALAPPDATA 'ArcticC-tic-tac-toe-results.txt'
dotnet run --project ArcticC -c Release -- run Examples/tic-tac-toe.arcticc -- $scores
~~~

To play the standalone executable on Windows, build it with GCC and launch it
from the same PowerShell window.

~~~powershell
$gameDir = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ('ArcticC-' + [guid]::NewGuid().ToString('N')))
$gameExe = Join-Path $gameDir.FullName 'tic-tac-toe.exe'
dotnet run --project ArcticC -c Release -- compile Examples/tic-tac-toe.arcticc -o $gameExe
if ($LASTEXITCODE -eq 0) { & $gameExe $scores }
~~~

## Native compilation (development checkout)

By default, the `compile` command translates a local `.arcticc` file and its
imports into a hosted native executable. The existing `ArcticC 0.1.0-alpha`
tool package predates this command, so use a development checkout that contains
the native compiler.

This PowerShell example keeps the generated program in a new isolated temporary
directory and runs the known output path explicitly after compilation:

~~~powershell
$arcticBuild = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ("arcticc-native-" + [guid]::NewGuid().ToString("N")))
dotnet run --project ArcticC -c Release -- compile Examples/native-smoke.arcticc -o (Join-Path $arcticBuild.FullName 'native-smoke.exe')
if ($LASTEXITCODE -eq 0) { & (Join-Path $arcticBuild.FullName 'native-smoke.exe') }
~~~

Expected program output:

~~~text
native clamp: 10
native loop: 0 1 2
~~~

Compilation does not run the executable automatically.

### Freestanding Multiboot image

`--target freestanding` builds a raw x86-32 Multiboot v1 kernel image instead
of a hosted executable. The first profile accepts only top-level `izpisi` calls
whose single argument is a string or character literal; other syntax produces
an explicit diagnostic. The default output is a `.bin` file beside the source;
custom output names must also end in `.bin`, and existing targets are never
overwritten.

The following PowerShell example creates an isolated output directory, compiles
only if the output does not already exist, and runs the image only after a
successful build:

~~~powershell
$freestandingBuild = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ("arcticc-freestanding-" + [guid]::NewGuid().ToString("N")))
$image = Join-Path $freestandingBuild.FullName 'freestanding-hello.bin'
dotnet run --project ArcticC -c Release -- compile --target freestanding Examples/freestanding-hello.arcticc -o $image
if ($LASTEXITCODE -eq 0) {
    & qemu-system-i386 -machine 'pc,accel=tcg' -m 32M -nodefaults -no-user-config -display none -monitor none -serial none -nic none -debugcon stdio -device 'isa-debug-exit,iobase=0xf4,iosize=0x04' -kernel $image
    if ($LASTEXITCODE -ne 33) { throw "Unexpected QEMU exit code: $LASTEXITCODE" }
}
~~~

Expected debug-console output:

~~~text
Zivjo iz ArcticC
~~~

Exit code `33` is the expected successful QEMU debug-exit result. The same
arguments may be passed to `qemu-system-x86_64`. This test deliberately attaches
no disks and disables networking; use it only in QEMU and do not write or boot
the image on physical media.

See the
[native-compilation reference](docs/language-reference.md#native-compilation)
for output, GCC, dependency, and numeric-behavior details.

## Command line

During development, prefix each command with `dotnet run --project ArcticC --`:

| Command | Purpose |
| --- | --- |
| `run <source> [-- <args...>]` | Run a file or stdin source, with optional program arguments. |
| `run --trace <source> [-- <args...>]` | Show the lexer/parser trace and run the source. |
| `tokens <source>` | Print the token stream without running the program. |
| `ast <source>` | Print the parsed representation without running the program. |
| `compile <file> [-o <output>] [--gcc <path>]` | Build a hosted native executable. |
| `compile --target freestanding <file> [-o <image>] [--gcc <path>]` | Build a raw Multiboot image. |
| `test [<file\|directory>]` | Run ArcticC test scripts. Defaults to the project's `tests` directory. |
| `fmt [--check] <file\|directory>` | Format ArcticC files or check their formatting. |
| `repl` | Start the interactive read-evaluate-print loop. |
| `--help`, `-h` | Show command usage. |
| `--version`, `-V` | Show the ArcticC version. |

Running ArcticC without arguments also starts the REPL for compatibility with
the original interface. For `run`, `--trace` may appear on either side of the
source argument before the `--` separator. For `compile`, `-o`, `--gcc`, and
`--target freestanding` may appear before or after the source file.

Normal program output is written to standard output. Trace output and
diagnostics are written to standard error. A command exits with `0` on success,
`1` for an ArcticC language diagnostic, and `2` for invalid command usage or a
source-file read error. Native GCC, toolchain, and output failures also use `2`.

Inside the REPL, source lines are appended to a buffer. Use `run` to execute
that buffer, `tokens`/`lexer` or `ast` to inspect it, `clear`/`reset` to empty
it, and `exit`/`quit` to leave. `run` keeps the source buffer but executes it
with a fresh runtime.

For example:

~~~console
dotnet run --project ArcticC -- tokens Examples/hello.arcticc
dotnet run --project ArcticC -- repl
~~~

## Build a local tool package

ArcticC is packaged as a .NET tool named `ArcticC` with the command `arcticc`.
You can build and install the package locally without publishing it:

~~~console
dotnet pack ArcticC --configuration Release --output artifacts
dotnet tool install --tool-path .tools ArcticC --source artifacts --version 0.1.0-alpha
~~~

Run the installed tool with `./.tools/arcticc` on macOS/Linux or
`.\.tools\arcticc.exe` in PowerShell. Remove `.tools` when the local installation
is no longer needed.

## Development

Restore, build, and run all tests from the repository root:

~~~console
dotnet restore ArcticC.sln
dotnet build ArcticC.sln --configuration Release --no-restore
dotnet test ArcticC.sln --configuration Release --no-build
~~~

The main directories are:

- `ArcticC/` — interpreter and command-line application;
- `ArcticC.Tests/` — lexer, parser, evaluator, and CLI tests;
- `Examples/` — runnable `.arcticc` programs;
- `Lib/` — standard-library sources embedded in the application and package;
- `docs/` — language documentation.

CI runs the build and test suite on Windows and Linux. It also verifies that the
local .NET tool package can be created and launched.

## License

ArcticC is available under the [MIT License](LICENSE).
