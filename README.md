# ArcticC

[![CI](https://github.com/zannx/ArcticC/actions/workflows/ci.yml/badge.svg)](https://github.com/zannx/ArcticC/actions/workflows/ci.yml)
[![CodeQL](https://github.com/zannx/ArcticC/actions/workflows/codeql.yml/badge.svg)](https://github.com/zannx/ArcticC/actions/workflows/codeql.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

ArcticC is a general-purpose programming language in alpha. Its interpreter
and native compiler are written in C#. Source files use the `.arcticc` extension.

## Features

- decimal, Boolean, string, character, and `null` values, plus mutable arrays,
  growable lists, dictionaries, and instances of user-defined types;
- Unicode identifiers and assignment-based variables;
- arithmetic, string concatenation, numeric string conversions, and strict
  logical expressions with `and`, `or`, `not`, and `xor`;
- `if`/`else if`/`else`, `while`/`for` with `break` and `continue`, and
  `switch` with explicit `fallthrough`;
- functions, numeric math built-ins, and a bounded `sleep` built-in;
- hosted console input with `readLine()` or `preberi()`, output with
  `print(value)` or `izpisi(value)`, and command-line arguments with `args()`;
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

A minimal ArcticC program uses `print` and includes `\n` to end the line.

~~~arcticc
func greet(name) {
    print("Hello, ");
    print(name);
    print("\n");
}

greet("ArcticC");
~~~

## Module public interfaces

Declare public module functions with `export func` and constructors with
`export type`. Call them through an alias from `import ... as ...`. Use `api`
to read the public declarations of a source file. [Example project](Examples/module-exports/main.arcticc) · [Module exports](docs/language-reference.md#public-module-interface)

~~~powershell
dotnet run --project ArcticC -c Release -- api Examples/module-exports/racun.arcticc
dotnet run --project ArcticC -c Release -- run Examples/module-exports/main.arcticc
~~~

## Slovenian keyword aliases

Put `#jezik sl` on its own line before the code to use aliases such as
`če`, `dokler`, and `vrni` alongside English keywords. Use `func` to declare
functions and `xor` for exclusive OR in either mode. Use `izpisi(value)` for
output in Slovenian code. Existing English sources can also use `izpisi(value)`.
[Example source](Examples/slovenski-keywordi.arcticc) · [Keyword table](docs/language-reference.md#slovenian-keyword-aliases)

~~~arcticc
#jezik sl
izpisi("Živjo, ArcticC!\n");
~~~

~~~powershell
dotnet run --project ArcticC -c Release -- run Examples/slovenski-keywordi.arcticc
~~~

## Windows desktop editor

ArcticC IDE opens, edits, and saves `.arcticc` files. It highlights keywords,
literals, comments, operators, and punctuation, including Slovenian keywords
in files that use `#jezik sl`. Line numbers stay aligned with the code when you
scroll, and the line containing the cursor is highlighted in the left gutter.

The **Raziskovalec** pane shows folders and `.arcticc` files. Double-click a
file or press **Enter** to open it. Use **Odpri mapo** to select a workspace,
or open a source file to start from the nearest `arcticc.json` project or its
folder. **Ctrl+Shift+E** shows or hides the pane. Right-click a folder or the
project root and choose **Nova datoteka .arcticc** or **Nova mapa** to create
an entry there. The IDE adds the `.arcticc` extension when needed and opens
new source files in a tab.

Right-click a source file or a subfolder and choose **Preimenuj** to rename
it. Open tabs follow the new path, including files inside a renamed folder.
**Izbriši** asks for confirmation and sends the selected entry to the Windows
Recycle Bin. Tabs with unsaved changes stay open as unsaved copies.

Select **Izreži** or **Kopiraj** in the same menu, then right-click the
destination folder or project root and select **Prilepi**. The IDE keeps this
selection in the current window. Copying an entry into its own parent adds
`- kopija` to the new name. Existing entries are protected, and open tabs
follow their files when you move them.

Files open in separate tabs. Switching tabs keeps unsaved edits, the cursor
position, and the undo history for each file. An asterisk marks a tab with
unsaved edits. Use **Ctrl+Tab** to switch tabs, **Ctrl+S** to save the active
file, and **Ctrl+W** to close the active tab. Closing a changed tab prompts
you to save it.

Type a module alias followed by `.` or press **Ctrl+Space** after the dot to
see its public functions and types. Use the arrow keys to select a member and
press **Enter** or **Tab** to insert it. Typing `(` after a module member name
shows its parameters.

The editor checks syntax and imports as you type. It marks the first problem
and displays a diagnostic below the code. Click the diagnostic to jump to its
source location.

From the repository on Windows with the .NET 10 SDK and Desktop Runtime, run:

~~~powershell
dotnet run --project ArcticC.Ide -c Release
~~~

Omit the argument to see the startup screen. **Odpri projekt** opens an
existing `arcticc.json` project. **Ustvari projekt** offers three templates.
**Konzolna aplikacija** is the default and creates `arcticc.json` with a runnable
`main.arcticc`. **Prazen projekt** creates only `arcticc.json`, so you can add
your own source files. **Vizualna aplikacija** creates a browser interface and
its ArcticC event handlers. The startup screen also lists
recent projects and offers **Odpri urejevalnik** for standalone files.
Pass a project folder, its manifest, or an `.arcticc` or `.arcticui` file to open it directly.
In an existing window, **Projekt** opens the same project chooser and keeps
your open tabs and edits.

In a console project, press **F5** to run the current editor contents in the interpreter and see the
output in the lower pane. While it runs, type a line in the input field and press **Enter** to
send it to the program. Press **Shift+F5** to stop the run.

Select **Release** or **Debug** under **Konfiguracija**, then click
**Prevedi .exe** or press **Ctrl+Shift+B** to save a standalone Windows
executable. Release is the default and enables GCC optimizations. Debug
includes symbols and source-line mappings for GDB. The editor asks before
replacing an existing executable.

Under **Platforma**, **Any CPU** uses GCC's default architecture. Select **x86**
for a 32-bit executable or **x64** for a 64-bit executable. Each selection applies
to both normal builds and the native debugger. An explicit architecture requires
a GCC toolchain capable of building it. The IDE remembers **Konfiguracija**
and **Platforma** for each project in the current Windows user's settings.

To debug a native Windows executable, save the source and click in the left
margin or press **F9** to set a breakpoint. Click **Razhrošči** or press
**F6** to build and start under GDB. **F6** also continues a paused session,
**F10** steps over the current statement, and **Shift+F5** stops it.
If you start without breakpoints, the IDE tries to stop at the first
executable line.

The right pane shows variables and their addresses when paused. Double-click a
variable to read 64 bytes at its address, or enter a hexadecimal address in
**Pomnilnik**. The pane also shows CPU registers, the call stack, and machine
instructions. The IDE uses the source file's directory as the program's
working directory and builds the executable in a temporary directory.
The debugger looks for `gdb.exe` on PATH and in the standard MSYS2 toolchain
directories. Set `ARCTICC_GDB` to an absolute path to select a specific GDB.

### Visual applications

Create a **Vizualna aplikacija** project and edit `layout.arcticui` to change
the interface. The layout tab opens in **Oblikovalnik**. Drag a widget from
the toolbox onto the preview, or select a toolbox item and press **Enter**.
Switch to **XML** to view or edit the generated markup. A double-click on a
preview button opens its function in `main.arcticc` or creates one and sets
the `Click` attribute. A button becomes active in the browser after you assign
its `Click` function. Save the changed tabs with **Ctrl+S**.

Click a widget in the preview to edit it in **Lastnosti**. Depending on the
widget, the panel offers text, a placeholder, dimensions, font size, and
foreground and background colors. Press **Enter** or leave the field to update
the preview and XML. Sizes use pixels and colors use `#RRGGBB`. Clear an
optional size or color to restore the default. The hosted page uses the same
settings.

The XML vocabulary supports `Window`, `StackPanel`, `TextBlock`, one `TextBox`,
and `Button`. A handler takes one string argument with the text from the form
and returns a string to display. Press **F5**, choose a listening address and
port, and click **Zaženi** to open the interface in your browser. **Shift+F5**
stops the host. Save changes and restart the host to load them.

The host listens on `127.0.0.1:8080` by default. To open the interface from
another device on a trusted local network, select the computer's LAN IPv4
address in the IDE or pass it to the CLI. Devices that can reach the chosen
address and port can use the interface over HTTP.

~~~powershell
arcticc serve . --host 192.168.1.25 --port 8080
~~~

Replace the example address with the computer's own LAN IPv4 address. Open
the URL printed by the host. **Ctrl+C** stops a command-line host.

Open `Examples/freestanding-visual-counter` to edit the bootable counter in
the same designer. Its `arcticc.json` sets `"target": "freestanding"`. For this
project, **V brskalniku** (**Ctrl+F5**) opens a preview on localhost.
The browser displays the guest framebuffer as a lossless image and sends
input to that QEMU guest. **F5** opens the same project in QEMU's graphical
window. In both previews the kernel draws `layout.arcticui` and runs the
handlers in `main.arcticc`. Saving either file or an optional
`boot.arcticui` or `desktop.arcticui` rebuilds and restarts the localhost preview on the same
address. Its kernel state starts from scratch
after a successful reload. **Shift+F5** stops the current preview. Set `ARCTICC_QEMU`
to the full path of a QEMU executable before starting the IDE, or put
`qemu-system-i386.exe` or `qemu-system-x86_64.exe` on PATH. The
[command-line example](#freestanding-visual-counter) builds the same image.
The [freestanding text input example](#freestanding-visual-text-input) adds
a `TextBox` and displays the button handler's result in a `TextBlock`.
The [LAN settings example](#freestanding-lan-settings) uses the same
designer to build an application-style settings panel for the boot target.

## Operating-system projects

Choose **Operacijski sistem** when creating a project in ArcticC IDE. The
template opens on `ui/desktop.arcticui`. Each application has a folder under
`ui/apps/` for its layout, ArcticC code, and any local artwork. For example,
`ui/apps/belezka/` contains `belezka.arcticui` and `belezka.arcticc`, and
`ui/apps/datoteke/` contains both file-manager windows and their code. In
the Designer, double-clicking a button opens its handler in the adjacent
ArcticC file when the OS entry point imports that file without an alias.
The boot screen, desktop, launcher and terminal layouts are in `ui/`.
`src/main.arcticc` wires the applications and shared system modules into the kernel.

Right-click a folder in the IDE Explorer and choose **Nova OS aplikacija…**.
The IDE creates a form and its paired ArcticC source in `ui/apps/` and adds
the import to the OS entry point. In the running OS, open the app from
**Nadzorna plošča → Moje aplikacije**.

Open **Start → Nadzorna plošča → Terminal**, enter `help`, and press **Enter** to see the
available commands. The terminal runs common CMD commands against the guest's
ArcticFS volume. Use the arrow keys to recall commands and `exit` to return to
the desktop. Type a guest `.bat` filename to run it, or connect commands with
`|`, for example `echo ArcticC | find "ArcticC"`.

Use **F5** for the QEMU preview or **Zgradi sliko OS**
(**Ctrl+Shift+B**) to export a Multiboot `.bin` image or a Multiboot ELF32
`.elf` kernel. The supported reference platform is 32-bit x86. Apps share the
kernel and each keeps its own UI state while the desktop shows one at a time.
The system template configures `system.img` as its persistent virtual disk.
The IDE initializes it on first preview and reuses it on subsequent launches.

The same flow is available from the terminal.

~~~powershell
arcticc new-system .\MojOS
arcticc disk init .\MojOS\system.img
arcticc image .\MojOS --format elf
~~~

Open the [reference project](Examples/freestanding-os/arcticc.json) or read
the [operating-system project guide](docs/language-reference.md#operating-system-projects).

## Standard library

The bundled modules cover collections, streams, directories, TCP and HTTP,
JSON, CSV, XML, YAML, timers, date and time, cryptography, assertions, and logging.
[Standard library API and examples](docs/standard-library.md)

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

Add `--debug` to a hosted build to include debug symbols and map generated
code to the original `.arcticc` lines. This uses GCC `-g -O0` so GDB can see
variables and parameters while paused.

### Freestanding Multiboot image

`--target freestanding` builds a raw x86-32 Multiboot v1 kernel image. The
profile supports variables, functions, conditions, and loops. A kernel can
read serial input with `readChar()`, display the Multiboot memory map with
`printMemoryMap()`, reserve guest RAM with `allocateMemory(bytes)`,
and read the timer counter with `ticks()`. [Console source](Examples/freestanding-console.arcticc) · [Built-ins and Slovenian aliases](docs/language-reference.md#freestanding-target)

From the development checkout, build the image and start QEMU with its
serial port connected to the PowerShell terminal.

~~~powershell
$freestandingBuild = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ("arcticc-freestanding-" + [guid]::NewGuid().ToString("N")))
$image = Join-Path $freestandingBuild.FullName 'freestanding-console.bin'
dotnet run --project ArcticC -c Release -- compile --target freestanding Examples/freestanding-console.arcticc -o $image
if ($LASTEXITCODE -eq 0) {
    & qemu-system-i386 -machine 'pc,accel=tcg' -m 32M -no-user-config -nodefaults -display none -monitor none -serial stdio -nic none -no-reboot -device 'isa-debug-exit,iobase=0xf4,iosize=0x04' -kernel $image
    if ($LASTEXITCODE -ne 33) { throw "Unexpected QEMU exit code: $LASTEXITCODE" }
}
~~~

Type a command at the `arcticc> ` prompt and press Enter. `help` lists the
commands. `mem` lists available and reserved ranges, `alok` reserves a
4096-byte block and prints its address, and `tick` prints the timer counter.
Run the same image again with `-m 64M` to compare the memory map.

~~~text
arcticc> ping
pong
arcticc> quit
Konec.
~~~

Exit code `33` is the expected successful QEMU debug-exit result. The same
arguments may be passed to `qemu-system-x86_64`. This QEMU setup runs without
attached disks or networking.

#### Freestanding visual counter

Use `--layout` to build a kernel with the project's `.arcticui` layout.
The counter example draws a label and a button in a 1024×768 framebuffer
with antialiased glyphs rasterized from Noto Sans Mono. The glyph data uses
the [SIL Open Font License](ArcticC/Compiler/FreestandingFont.OFL.txt).
Each left click on **Povecaj** calls `Povecaj` in `main.arcticc` and updates
the counter. The terminal prints `GUI ready` and the value after each click.
Close the QEMU window to end the run.

~~~powershell
$counterProject = 'Examples/freestanding-visual-counter'
$counterBuild = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ("arcticc-counter-" + [guid]::NewGuid().ToString("N")))
$counterImage = Join-Path $counterBuild.FullName 'counter.bin'
dotnet run --project ArcticC -c Release -- compile --target freestanding "$counterProject/main.arcticc" --layout "$counterProject/layout.arcticui" -o $counterImage
if ($LASTEXITCODE -eq 0) {
    & qemu-system-i386 -machine 'pc,accel=tcg' -m 32M -no-user-config -nodefaults -device VGA -monitor none -serial stdio -nic none -no-reboot -kernel $counterImage
}
~~~

#### Freestanding visual text input

Open [the input project](Examples/freestanding-visual-input/arcticc.json)
in the IDE and press **F5**. Click the field or press **Tab**, type, and click
**Prikazi**. The ArcticC handler receives the input as a string and returns
the value shown at `{result}` in `layout.arcticui`. **Backspace** deletes
the last character and **Esc** leaves the field. The localhost preview
supports typing **č**, **š**, **ž**, and their uppercase forms.

To boot from the command line, use the diskless counter command above with
`Examples/freestanding-visual-input` as `$counterProject`.

#### Freestanding LAN settings

Open [the LAN settings project](Examples/freestanding-visual-lan/arcticc.json)
in the IDE to edit its layout and press **F5** for the QEMU preview. The
form demonstrates local settings input and feedback. The preview starts
QEMU without disks or a network adapter.

The project separates the loading screen in `boot.arcticui`, the desktop
in `desktop.arcticui`, the settings window in `layout.arcticui`, and its
logic in `main.arcticc`. Open a layout in the IDE designer to edit it.
**F5** shows the loading screen first and opens the desktop with Slovenian
QWERTZ in the QEMU window. Open **Start** and select **Nastavitve**.

For the identical framebuffer in a browser, press **Ctrl+F5** in the IDE
or launch the loopback preview from the repository root.

~~~powershell
dotnet run --project ArcticC -c Release -- serve Examples/freestanding-visual-lan --pixels --host localhost --port 8080
~~~

To boot from the command line, use the diskless counter command above with
`Examples/freestanding-visual-lan` as `$counterProject`. Add the options
`--boot-layout "$counterProject/boot.arcticui"`,
`--desktop-layout "$counterProject/desktop.arcticui"`, and `--keyboard sl`
to include the complete desktop project.

The same arguments work with `qemu-system-x86_64`. QEMU loads the image
through `-kernel` with no attached disks or network device.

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
| `api <source>` | Print public function signatures and type fields declared in the source. |
| `check <source>` | Check syntax and resolve imports, including dependencies. |
| `compile <file> [--debug] [--arch anycpu\|x86\|x64] [-o <output>] [--gcc <path>]` | Build a hosted native executable with optional debug symbols and a target architecture. |
| `compile --target freestanding <file> [--layout <file.arcticui>] [--boot-layout <file.arcticui>] [--desktop-layout <file.arcticui>] [--keyboard us\|sl] [-o <image>] [--gcc <path>]` | Build a raw Multiboot image with optional visual layouts and keyboard mapping. |
| `new-system <destination>` | Create a freestanding operating-system project from the IDE's template. |
| `disk init <image>` | Create a blank, 1 MiB ArcticC storage image. |
| `image <project> [--format bin\|elf] [--hardware-preview] [--keyboard us\|sl] [-o <image>] [--gcc <path>]` | Build a freestanding Multiboot kernel. The raw hardware preview requests a bootloader framebuffer and disables ATA storage. |
| `serve <project> [--pixels] [--host <IPv4 address>] [--port <port>]` | Host a visual project in the browser over HTTP. Use `--pixels` for the exact QEMU framebuffer of a freestanding project on loopback. |
| `test [<file\|directory>]` | Run ArcticC test scripts. Defaults to the project's `tests` directory. |
| `fmt [--check] <file\|directory>` | Format ArcticC files or check their formatting. |
| `repl` | Start the interactive read-evaluate-print loop. |
| `--help`, `-h` | Show command usage. |
| `--version`, `-V` | Show the ArcticC version. |

Running ArcticC without arguments also starts the REPL for compatibility with
the original interface. For `run`, `--trace` may appear on either side of the
source argument before the `--` separator. For `compile`, `--debug`, `--arch`, `--layout`, `-o`, `--gcc`, and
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
dotnet run --project ArcticC -- check Examples/module-exports/main.arcticc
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
