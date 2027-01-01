# ArcticC

[![CI](https://github.com/zannx/ArcticC/actions/workflows/ci.yml/badge.svg)](https://github.com/zannx/ArcticC/actions/workflows/ci.yml)
[![CodeQL](https://github.com/zannx/ArcticC/actions/workflows/codeql.yml/badge.svg)](https://github.com/zannx/ArcticC/actions/workflows/codeql.yml)
[![License: GPL-2.0-only](https://img.shields.io/badge/license-GPL--2.0--only-blue.svg)](LICENSE)

ArcticC is a programming language with English and Slovenian keywords.
Write a script, split an application across modules or compile an x64 executable.
The compiler is [written in ArcticC](compiler/README.md).

[Try it in your browser](https://zannx.github.io/ArcticC/) · [Latest release](https://github.com/zannx/ArcticC/releases/latest) · [First steps](docs/getting-started.md) · [Browse #arcticc](https://github.com/topics/arcticc) · [Privacy policy](https://zannx.github.io/ArcticC/privacy.html)

## Try ArcticC without installing anything

Open the [Playground](https://zannx.github.io/ArcticC/), replace the editor contents
with this program and press **Run**. A sensor takes a reading every five minutes.

~~~arcticc
func minutes(readings: number): number {
    return readings * 5;
}
print(minutes(3));
~~~

The result is `15`. Replace the last line with `izpiši(minutes(4));` and run it
again. The Slovenian spelling of `print` works too, and four readings give `20`.

In the first lesson, make a weather station send `OK` at startup. Choose
[English](https://zannx.github.io/ArcticC/?lesson=signal&lang=en) or
[Slovenščina](https://zannx.github.io/ArcticC/?lesson=signal&lang=sl).

## Downloads

Choose your platform to run ArcticC locally. For Windows and Linux, install the
[.NET 10 runtime](https://dotnet.microsoft.com/download/dotnet/10.0) listed below,
extract the matching archive from the [latest release](https://github.com/zannx/ArcticC/releases/latest)
and open a terminal in the extracted folder.

| Platform | What to install | Check the CLI |
| --- | --- | --- |
| Windows x64 | .NET 10 Desktop Runtime and the archive ending in `-win-x64.zip` | `.\arcticc.exe --version` in PowerShell |
| Linux x64 | .NET 10 Runtime and the archive ending in `-linux-x64.tar.gz` | `./arcticc --version` |
| macOS | Use the [Homebrew tap](https://github.com/zannx/homebrew-arcticc) with `brew install zannx/arcticc/arcticc` | `arcticc --version` |

Save the example above as `sensor.arcticc` in your working folder. On Windows,
run `.\arcticc.exe run --safe sensor.arcticc` or open `ArcticC.Ide.exe` for the IDE.
On Linux, run `./arcticc run --safe sensor.arcticc`. On macOS, use
`arcticc run sensor.arcticc` for this trusted example. The macOS interpreter
runs with your account's permissions and does not support `--safe`.

Later examples assume `arcticc` is on your `PATH`. If you use an extracted archive,
keep using `.\arcticc.exe` or `./arcticc` in that folder.
See the [installation guide](docs/distribution.md) for package managers and updates
or [build from source](#build-from-source) to work on ArcticC itself.

## New in ArcticC 2.2.1

The CLI now uses the [community registry on GitHub Pages](https://zannx.github.io/ArcticC/community.html#libraries-list) by default with `--community`. Try `arcticc pkg search meritve --community` or [pair the CLI with the Playground](docs/github.md).

### Also in 2.2

- Build a [Windows desktop app](docs/desktop.md) and replay its events on Windows or Linux.
- Preview a [GitHub upload in the IDE](docs/github.md) and [submit an independent project](community/SHOWCASE.md).
- Read the [standalone handbook](playground/README.md#standalone-handbook) offline or teach [six lessons in Slovenian](docs/sola.md).
- [Reproduce the measurements](docs/benchmarks.md) with ArcticC, C, Go and Python.

[Download 2.2.1](https://github.com/zannx/ArcticC/releases/tag/v2.2.1) or read the [release notes](docs/release-2.2.md).

## Check, run and compile

From the extracted Windows or Linux x64 archive, use
`arcticc check --safe Examples/typed.arcticc` to check a program, then
`arcticc run --safe Examples/typed.arcticc` to run with file, network,
time and memory limits. See the [limits and trust model](docs/release-2.1.md#what-these-controls-protect).

The compiler builds itself for Windows and Linux x86-64. Use
`arcticc compile Examples/typed.arcticc --verbose` in the full package.
The full CLI and IDE compile ordinary x64 applications without a local GCC
installation. See [compiler selection](docs/release-2.1.md#choose-a-compiler)
and the [standalone compiler](compiler/README.md#language-subset).

[Open a multi-file project](https://zannx.github.io/ArcticC/?project=1) or [run the Playground locally](playground/README.md).
Explore [refactoring](docs/refactoring.md), [incremental builds](docs/incremental.md),
[SQLite](docs/sqlite.md), [web export](docs/web-export.md) and [Frost Relay](https://zannx.github.io/ArcticC/frost-relay.html).
See [Contributing](CONTRIBUTING.md) to share a project or help with [GitHub Linguist support](linguist/README.md).

## Publish a project

Create your own repository from a game, desktop application, microcontroller
or modular project. Preview the files offline before connecting to GitHub.

~~~sh
arcticc new game ice-run --github
arcticc github ice-run --starter game --template --dry-run
~~~

The [publishing guide](docs/github.md) covers file review, visibility and
confirmation in the IDE and terminal. [Open the project wizard](https://zannx.github.io/ArcticC/publish.html).

## Learn and build

Read the [getting started guide](https://zannx.github.io/ArcticC/docs.html),
browse [projects to download](https://zannx.github.io/ArcticC/projects.html) or [run the site locally](playground/README.md#run-locally).

With the ArcticC CLI, try these commands in a new directory.

~~~sh
arcticc new game ice
arcticc test ice/tests
arcticc run ice/main.arcticc
arcticc install telemetry --bundled --project readings
~~~

Choose another [template](docs/templates.md), learn how to
[install packages offline](docs/packages.md#install-a-library)
or [start an independent project with automated tests](community/SHOWCASE.md).

### Explore the ArcticC ecosystem

| Want to… | Start here |
| --- | --- |
| Learn ArcticC | [32 English and Slovenian exercises](docs/course.md) across four projects |
| Build an independent project | [Three challenges](docs/challenges.md) with local checks and a GitHub Actions workflow |
| Use or submit libraries | [Package registry](docs/registry.md) with source, license and version checks |
| Build an application | [Game, dashboard, local HTTP and microcontroller SDK](docs/sdk.md) |
| Teach a class | [School and university kit](docs/education.md) with printable worksheets |
| Host a team contest | [Offline contest kit and scoring](docs/challenges.md#team-contest) |
| Verify public adoption | [Snapshot and counting method](docs/ecosystem.md) |

Start in [Academy](https://zannx.github.io/ArcticC/academy.html)
or [browse libraries, SDK downloads and project statistics](https://zannx.github.io/ArcticC/community.html).
Use the CLI to host [Frost Relay locally](https://zannx.github.io/ArcticC/docs-sdk.html#real-time-2d-games) or run the weather API.
The portable SDK includes local modules for selected older examples.

## Editor support and guides

The CLI includes a language server and debugger.
The [VS Code extension](https://marketplace.visualstudio.com/items?itemName=arcticc.arcticc-language)
uses the installed CLI for diagnostics and completion.

The [1.x compatibility policy](docs/compatibility.md) describes the supported
language, tooling and migration from 0.5.0-beta.2. Existing unannotated programs
can keep using dynamic values.

| What you can do | Start here |
| --- | --- |
| Speed up tight arithmetic loops, small functions and collection reads | [Compiler optimizations and measurements](docs/optimizations.md) |
| Check selected parameters, return values, fields and locals before running | [Optional types](docs/types.md) and [example](Examples/typed.arcticc) |
| Publish, install and lock source libraries | [Package manager](docs/packages.md) |
| Compile Linux applications for ARM64 and RISC-V 64 | [Cross compilation and QEMU](docs/linux-targets.md) |
| Use live diagnostics, completion and navigation in an editor | [Language server and VS Code client](docs/lsp.md) |
| Set breakpoints and step through ArcticC functions | [Debugging in VS Code](editors/vscode/README.md#debug-a-program) |
| Highlight ArcticC in a TextMate-compatible editor | [Standalone MIT grammar](https://github.com/zannx/ArcticC-Grammar) |
| Run independent functions on worker threads and await results | [Asynchronous jobs](docs/concurrency.md) and [example](Examples/workers.arcticc) |

See the [2.2 changes](docs/release-2.2.md) and the [2.1 platform limits](docs/release-2.1.md).

## Features

- decimal, Boolean, string, character, and `null` values, plus mutable arrays,
  growable lists, dictionaries, and instances of user-defined types;
- Unicode identifiers, assignment-based variables and explicit block locals;
- arithmetic, string concatenation, numeric string conversions, and strict
  logical expressions with `and`, `or`, `not`, and `xor`;
- `if`/`else if`/`else`, `while`, counted and element-based `for` loops,
  and `switch` with enum coverage checks and explicit `fallthrough`;
- string interpolation, named arguments and default parameter values;
- functions, numeric math built-ins, and a bounded `sleep` built-in;
- hosted console input with `readLine()` or `preberi()`, comma-separated output
  with `print(first, ...)` or `izpiši(prva, ...)`, and command-line arguments
  with `args()`;
- top-level source imports with optional namespaces and bundled libraries
  for math, strings with regular expressions, and text files;
- project dependencies, semantic checks in the IDE and `arcticc check --strict`,
  a test runner and a source formatter;
- executable compilation with the bundled x64 tools or a trusted GCC toolchain;
- a REPL plus commands for running and inspecting source files.

See the [language reference](docs/language-reference.md) for the exact supported
syntax and runtime rules. Try the [Slovenian language tour](Examples/language-tour.arcticc)
or see the [language development goal and acceptance tests](docs/language-goal.md).

## Build from source

To develop ArcticC itself, install [Git](https://git-scm.com/downloads) and
the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
The repository's `global.json` selects the expected SDK feature band while
allowing compatible .NET 10 feature-band roll-forward.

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
functions and `xor` for exclusive OR in either mode. Use `izpiši(value)` for
Slovenian output. The earlier `izpisi(value)` spelling still works in both
modes. With the original CLI 1.0.0 release, use `izpisi` or `print`.
[Example source](Examples/slovenski-keywordi.arcticc) · [Keyword table](docs/language-reference.md#slovenian-keyword-aliases)

~~~arcticc
#jezik sl
izpiši("Živjo, ArcticC!\n");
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

The IDE keeps recovery snapshots of unsaved tabs in
`%LOCALAPPDATA%\ArcticC\ide-recovery`. After an unexpected exit,
**Obnovitev dela** lets you select which drafts to restore. Choose
**Pozneje** to keep them available through the command palette. Restoring a
draft reopens it as an unsaved tab. If its file changed outside the IDE, the
save dialog lets you reload from disk or keep your edits and save a separate
copy.

Press **Ctrl+P** to find open tabs and ArcticC project files by name or path.
Press **Ctrl+Shift+P** to search the command palette by action or shortcut.
Use the arrow keys to select a result, **Enter** to open or run it, and
**Esc** to close the picker.

Press **Ctrl+Shift+F** to search for text in project source, layout, and manifest
files. Search uses the unsaved contents of open tabs and shows each match with
its file, line, column, and preview. Enable **Regex** for .NET regular
expressions. Use **Vključi datoteke** and **Izključi datoteke** to filter
project-relative paths with globs such as `src/**/*.arcticc`. Separate multiple
patterns with semicolons.

Enable **Predogled zamenjav**, enter the replacement, then click **Pripravi
predogled** to see a list of changed lines and a line-by-line diff for the
selected row. Multiple replacements on the same line are applied together.
Replacements that span lines stay together as a block. In regex mode, `$0`
inserts the whole match, `$1` inserts the first capture group, and `$$` inserts
a dollar sign. Select the lines or blocks to use and click **Uporabi izbrane**.
Changes go into unsaved tabs. Use the regular save command to write them to disk.

Press **F12** on a function or constructor call to select its declaration, or
on a file import to open its module. Navigation uses unsaved source buffers
and follows the module's export rules. In the Designer, select a button and
press **F12** to open its existing event handler. Press **Alt+Left** to return
to the previous location.

Press **Alt+F7** on a function or constructor to find its definition and
calls across the project. The results show the source line and open the exact
identifier. Search uses the unsaved contents of open tabs, follows module
exports and distinguishes same-named declarations in separate scopes.
**Shift+F6** previews a function rename before changing the editor buffer.
The rename proof covers hosted nested functions and top-level functions in an
unsaved source without imports. It checks that every direct call still selects
the corresponding declaration after the change.

Type a module alias followed by `.` or press **Ctrl+Space** after the dot to
see its public functions and types. Use the arrow keys to select a member and
press **Enter** or **Tab** to insert it. Typing `(` after a module member name
shows its parameters. **Ctrl+Space** in a local expression offers visible
functions, types, parameters and variables from the current source.

The editor checks syntax and imports as you type. It marks the first problem
and displays a diagnostic below the code. Click the diagnostic to jump to its
source location.

Press **Ctrl+Shift+M** to open **Težave**. **Preveri projekt** checks the
workspace's ArcticC sources, Designer layouts, and manifests. The checker uses
open buffers, including unsaved edits. Select a row and choose **Odpri mesto**
to open its file and source location. The same list includes reports from
builds, debugging, tests, and previews. An incomplete layout constraint links
to the relevant element or attribute in the XML editor.

Press **Ctrl+Alt+T** to run `tests/**/*.test.arcticc`. The IDE checks for
unsaved changes before using the files on disk. Each test runs in a separate
interpreter process with closed input. **Testi** shows completed results while
the suite is running. Select a result to see its output, or choose **Odpri test**
to jump to the failure or test file. **Shift+F5** stops the current test run.
Use **Zaženi izbrani test** to rerun one case or **Ponovi neuspele** to rerun
only the failures. Other completed results stay visible. A named **Testi**
profile can select a file or directory within the project.
In **Izpis**, select the program, build, debugger, tests, or preview log.
**Filtriraj besedilo izpisa** shows lines containing the text you enter.
Clear the filter to show the retained output for that channel.
**Zmogljivost** records the wall time, CPU time and observed peak working set
of completed interpreter, hosted-preview and graphical QEMU processes. The
QEMU row identifies the Windows host process.

From the repository on Windows with the .NET 10 SDK and Desktop Runtime, run:

~~~powershell
dotnet run --project ArcticC.Ide -c Release
~~~

Omit the argument to see the startup screen. **Odpri projekt** opens an
existing `arcticc.json` project. **Ustvari projekt** offers eight templates in 1.6.
Choose **Modularni projekt** to start with source modules and tests.
**Konzolna aplikacija** is the default and creates `arcticc.json` with a runnable
`main.arcticc`. **Prazen projekt** creates only `arcticc.json`, so you can add
your own source files. **Vizualna aplikacija** creates a browser interface and
its ArcticC event handlers. **Operacijski sistem** creates a freestanding
desktop project. **Igra**, **Namizna aplikacija** and **Mikrokrmilnik**
create the [same tested examples as the CLI](docs/templates.md).
The startup screen also lists
recent projects and offers **Odpri urejevalnik** for standalone files.
Pass a project folder, its manifest, or an `.arcticc` or `.arcticui` file to open it directly.
In an existing window, **Projekt** opens the same project chooser and keeps
your open tabs and edits. The project and workspace-folder choosers become
available again after the active run, build, or debug session ends.

In a console project, press **F5** to run `main.arcticc` or `src/main.arcticc`
in the interpreter, whichever the project uses. The current tab stays open,
and the IDE uses the entry tab's unsaved contents when it is open. The project
root is the working directory. **Ctrl+Alt+F5** runs the current `.arcticc`
tab by itself. With a standalone file, **F5** also runs the current tab.
While a program runs, type a line in the input field and press **Enter** to
send it to the program. Press **Shift+F5** to stop it.

Open **Profili zagona → Nov profil zagona** to name a profile and choose its
mode. Interpreter and GDB profiles support a project-relative entry file,
a working directory and arguments as a JSON list of strings, for example
`["Ana Novak", "--izpis"]`. Native build profiles can select Debug or Release
and a GCC architecture. Visual and freestanding projects also offer their
browser and QEMU targets. **F5** uses the chosen profile. **Privzeti zagon**
restores the project's standard **F5** action. Profiles and the active
selection are saved per project in the current Windows user's settings.

Select **Release** or **Debug** under **Konfiguracija**, then click
**Prevedi .exe** or press **Ctrl+Shift+B** to save a standalone Windows
executable. Release uses automatic compiler selection. Debug uses GCC and
includes symbols and source-line mappings for GDB. The editor asks before
replacing an existing executable. Project builds target the entry file.

Under **Platforma**, **Any CPU** uses the default host architecture. Select **x86**
for a 32-bit executable or **x64** for a 64-bit executable. Each selection applies
to both normal builds and the native debugger. Debug and x86 builds require
a matching GCC toolchain. The IDE remembers **Konfiguracija**
and **Platforma** for each project in the current Windows user's settings.

To [debug source in the IDE](docs/ide-source-debug.md), save the source and
click in the left margin or press **F9** to set a breakpoint. **F6** starts
the program in a separate interpreter process without GCC or GDB, unless
you selected a GDB or kernel profile. **F6** continues a paused session,
**F10** steps over the current statement and **Shift+F5** stops it.
Without breakpoints the debugger tries to stop at the first executable line.
The right pane shows local variables and the call stack. Debugging runs
with normal permissions. Use **Ctrl+Shift+F5** for restricted execution.

To debug a native Windows executable, use **Ctrl+F6** or **Razhrošči z GDB**.
In this mode the right pane also shows memory addresses. Double-click a
variable to read 64 bytes at its address, or enter a hexadecimal address in
**Pomnilnik**. The pane also shows CPU registers, the call stack, and machine
instructions. The working directory is the project root or the source file's
directory for a standalone file. The IDE builds the debug executable in a
temporary directory.
The debugger looks for `gdb.exe` on PATH and in the standard MSYS2 toolchain
directories. Set `ARCTICC_GDB` to an absolute path to select a specific GDB.

### Visual applications

Create a **Vizualna aplikacija** project and edit `layout.arcticui` to change
the interface. The layout tab opens in **Oblikovalnik**. Drag a widget from
the toolbox onto the preview, or select a toolbox item and press **Enter**.
Use **Drevo gradnikov** to select a nested widget with the mouse or keyboard.
The tree, preview, and **Lastnosti** use the same selection. The designer
keeps that selection across XML edits when it can identify the widget.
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

The XML vocabulary includes `Window`, `StackPanel`, `ConstraintLayout`,
`TextBlock`, one `TextBox`, and `Button`. A handler takes one string argument with the text from the form
and returns a string to display. Press **F5**, choose a listening address and
port, and click **Zaženi** to open the interface in your browser. **Shift+F5**
stops the host. Save changes and restart the host to load them.

For a responsive interface, add a **ConstraintLayout** from the toolbox and
place the widgets inside it. Select a widget and drag a handle from its edge
to the parent or to a named sibling. Set the widget ID, margins, bias and size
in **Lastnosti**. Clear **Prilagodi oknu** to enter a preview width and height
without changing the XML. Open the [responsive example](Examples/visual-constraints/arcticc.json)
or see the [layout reference](docs/language-reference.md#responsive-constraintlayout).

**Naprava predogleda** offers phone, tablet, laptop, and desktop viewport
presets. **Zasukaj predogled** swaps width and height. Choose **Po meri** to
return to your custom dimensions. When a constrained widget is selected,
**Lastnosti** shows its calculated bounds and its parent's dimensions in
logical pixels.

**Ctrl+Alt+V** opens the **Predogled** activity. It shows the target and the
current preparation, launch, running, stopping, or failure state. For a
running browser preview you can copy its address or open it from the panel.
Clear **Samodejno odpri v brskalniku** in the launch dialog to start the
server and open its address later. **Odpri izpis** shows the preview log.
For a hosted preview on loopback, **Preglej postavitev** opens the live
widget tree and measured bounds. The inspector reloads saved changes in
`layout.arcticui` or `main.arcticc`, keeping the current input and selection.
An invalid save shows a diagnostic while the inspector retains the last valid
layout. The regular browser preview keeps its launch-time layout.

With the **F5** QEMU window, **Premor** and **Nadaljuj** update the preview
state after QEMU confirms the change. **Zajemi PNG** saves the guest display
while running or paused. **Ustavi predogled** ends the IDE-owned QEMU process.
Use **Alt+Tab** to return to the IDE when QEMU is full screen.

The boot timeline records the build SHA-256, process ID, QMP confirmation and
kernel serial milestones. Every offset is measured by the host from the start
of preparation. Rows labelled **serijski izpis gosta** contain the exact guest
messages with the host's observation time. After QMP confirms the CPU is running,
the IDE waits up to 20 seconds for `GUI ready`. A timeout, `GUI unavailable`,
or a premature QEMU exit appears in the preview and its log.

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

To debug a freestanding project, create a **Jedro x86 · GDB** run profile
or choose **Razhrošči jedro x86 v QEMU** from the command palette. Set a
breakpoint on an executable ArcticC line with **F9** and start the profile
with **F5**. If there are no breakpoints, the IDE stops at the kernel's
ArcticC entry. **F10** steps to the next statement and **F6** continues.
The inspector shows 32-bit registers, stack, disassembly, and a 64-byte
memory view for a hexadecimal guest address. The graphical QEMU window
stays hidden in this profile. Set `ARCTICC_GDB` to a trusted local
`gdb.exe` or install it alongside GCC.

The debug log shows the SHA-256 of the Multiboot image and the matching
ELF32 symbols from the same build. Source navigation verifies the source
used by that build. The debugger uses private local named pipes and opens
no GDB TCP listener. Any configured ArcticFS storage is copied into the
temporary debug workspace, where guest writes are disposable.

Open [the diagnostics sample](Examples/freestanding-diagnostics) and choose
**Diagnostika jedra → Zaženi diagnostiko**. The diskless QEMU session captures
structured guest logs and a deliberate x86 invalid-opcode exception. It saves
the portable report after QEMU exits. Open `report.json` next to its saved
boot image, ELF symbols, and source files using **Odpri poročilo**. **Odpri
izvorno vrstico** verifies the build and jumps to `fault.arcticc:5`. For an
edited or unavailable project source, the IDE displays the archived source.

Freestanding `std:log` provides `info(category, message)`,
`warn(category, message)`, and `error(category, message)`. Diagnostic records
carry the guest tick counter, severity, and text. `panic(category, message)`
emits the error and raises an x86 exception at its call site. The diagnostics
view distinguishes guest faults, a readiness timeout, and an emulator exit.
Reports are stored under `%LOCALAPPDATA%\ArcticC\diagnostics` on Windows.

The [freestanding text input example](#freestanding-visual-text-input) adds
a `TextBox` and displays the button handler's result in a `TextBlock`.
The [LAN settings example](#freestanding-lan-settings) uses the same
designer to build an application-style settings panel for the boot target.

With configured ArcticFS storage, the IDE uses a separate COM3 channel for
window resize requests. COM1 carries console and package data, and COM2
carries package installation. Diskless window previews share a duplex
COM1 pipe for console output and display commands. QMP has a separate channel.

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
`.elf` kernel. The supported reference platform is 32-bit x86. Built-in desktop
apps keep their own UI state. You can open several windows, click one to bring
it to the front, and restore minimized windows from the taskbar.

Open **Analizator zagonskih slik** on the OS toolbar or in the command palette
to inspect a `.bin` or `.elf` before booting it. It opens the file read-only
and reports the format, entry point, load ranges, size, SHA-256, and any
framebuffer request in the Multiboot header. Select a second image to compare
the formats, checksums, sizes, and ranges. If you have just built an image in
the same IDE project, the analyzer opens it in the first pane.

The system template configures `system.img` as its persistent virtual disk.
The IDE initializes it on first preview and reuses it on subsequent launches.
To test storage on a disposable disk, open a fresh copy of the project and
choose a new path such as `qa-system.img` for its `storage` field. The IDE
creates a 1 MiB ArcticFS file when the guest starts. Keep the same temporary
file across guest restarts when testing persistence.

After stopping the guest, open **Brskalnik ArcticFS** from the OS toolbar
or the command palette. It opens a detached 1 MiB image read-only and
displays the volume version, SHA-256, folder tree, and metadata. It
understands ArcticFS v1 and v2, including compressed text and binary
files. Select a regular file and choose **Izvozi datoteko** to create a
new host file. Symbolic links are displayed with their target paths.

Open [the OS scenario project](Examples/freestanding-os-tests) and choose
**Zaženi preizkuse OS** to check boot, TextBox input, and persistence after a
restart. Select a folder for the result. The IDE builds once, runs the
cases in order, and saves `report.json`, raw serial logs for each boot, and
the requested PNGs. **Odpri rezultate preizkusov OS** in the command palette
reopens the most recent report folder for the current IDE session.

Define project scenarios in `os-tests.json`. Each case has a name and
expected complete serial lines in order. Optional `inputs` send logical
framebuffer clicks or key characters. Use `screenshot: true` to capture a
PNG after a passing case. Use `restartBefore: true` to close the current
guest and boot the same image again. Setting `storage: true` creates a
fresh 1 MiB ArcticFS disk that persists between boots within this test run.
Case output shows pass, failure, or skipped and the byte ranges of observed
serial evidence. A failed prerequisite skips later dependent cases.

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

To play the standalone executable on Windows, compile it with the installed CLI and launch it
from the same PowerShell window.

~~~powershell
$gameDir = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ('ArcticC-' + [guid]::NewGuid().ToString('N')))
$gameExe = Join-Path $gameDir.FullName 'tic-tac-toe.exe'
arcticc compile Examples/tic-tac-toe.arcticc -o $gameExe
if ($LASTEXITCODE -eq 0) { & $gameExe $scores }
~~~

## Native compilation

On Windows and Linux x86-64, the full CLI builds ordinary programs using its
bundled compiler. `--verbose` reports `Backend: self` for direct machine code or
`Backend: self (hosted)` for programs using the full runtime. The latter
normally reports `Code: x64 AOT`, including for workers and database programs.
If the generated code and operands exceed 512 KiB, it can use bytecode instead.
Both produce a single executable that runs without the ArcticC CLI or .NET.
`--backend self` requires a bundled compiler. Use `--backend aot` to require
native x64 code with the full runtime, `--backend bytecode` to request
bytecode, or `--backend gcc` to select GCC. Use `--debug` for
[interactive line debugging](docs/release-2.1.md#debug-a-compiled-program) or
`--incremental` for reuse on x64. Native GDB symbols and other architecture
builds still use GCC. Freestanding builds can use GNU Binutils directly.
Plain .NET source builds use GCC until you [bootstrap the compiler](compiler/README.md#build-from-a-checkout).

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

Add `--backend gcc --debug` to a hosted build to include debug symbols and map generated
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
| `check [--strict] <source>` | Check syntax, imports and type annotations. Add `--strict` to check names, arguments and fields. |
| `pkg <command>` | Manage versioned libraries. Use `pkg --help` for commands and registry options. |
| `lsp` | Start the language server on standard input and output. |
| `dap` | Start the source debugger on standard input and output. |
| `new <template> <directory>` | Create a game, desktop or microcontroller project. |
| `install [name[@version]]` | Install a library or restore dependencies. Use `--bundled` offline. |
| `compile <file> [--backend auto\|self\|aot\|bytecode\|gcc] [--debug] [--incremental] [--arch anycpu\|x86\|x64\|arm64\|riscv64] [-o <output>] [--gcc <path>]` | Build an executable with optional debugging and a target architecture. |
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
Build and install the package into `.tools` with the version from the project.

~~~powershell
$version = dotnet msbuild ArcticC/ArcticC.csproj -getProperty:Version
dotnet pack ArcticC --configuration Release --output artifacts
dotnet tool install --tool-path .tools ArcticC --source artifacts --version $version
~~~

In Bash, set `version=$(dotnet msbuild ArcticC/ArcticC.csproj -getProperty:Version)`
and pass `--version "$version"` to the install command.

Run the installed tool with `./.tools/arcticc` on macOS/Linux or
`.\.tools\arcticc.exe` in PowerShell. Remove `.tools` when the local installation
is no longer needed.

## Development

### Android Studio workflow study

| Android Studio workflow | ArcticC IDE adaptation |
| --- | --- |
| Code navigation, generation, and inspections help developers understand a project and jump to a problem. [Editor](https://developer.android.com/studio/intro/user-interface) · [Lint](https://developer.android.com/studio/write/lint) | Find usages by symbol identity and use the existing Problems window for source and layout diagnostics. Add a validated rename preview and completion for local symbols. |
| Run and debug configurations store options for launching applications and tests. [Run configurations](https://developer.android.com/studio/run/rundebugconfig) | Save named launch targets and file arguments for an ArcticC project, building on its Debug and Release settings and its existing interpreter, native and QEMU launch paths. |
| Layout Inspector examines a live application's component tree and properties. [Layout Inspector](https://developer.android.com/studio/debug/layout-inspector) | Preview common viewports in the Designer, show calculated widget bounds and inspect the hosted application's actual layout during preview. |
| Logcat searches live output and the Profiler measures CPU and memory. [Logcat](https://developer.android.com/studio/debug/logcat) · [Profiler](https://developer.android.com/studio/profile/index.html) | Filter console, build, debugger, test and preview output. Measure ArcticC processes locally and label the measured process. |
| Test tooling runs individual tests and reports results across configurations. [Testing](https://developer.android.com/studio/test) | Run individual tests, suites and previous failures while retaining the other result rows. |

#### Operating-system tooling roadmap

ArcticC IDE builds and inspects `.bin` and ELF32 images, controls its QEMU
window, and displays the guest framebuffer on loopback. The roadmap also
covers source-level debugging and guest diagnostics.

| Android Studio workflow | Proposed ArcticC OS workflow |
| --- | --- |
| APK Analyzer compares build artifacts. [APK Analyzer](https://developer.android.com/studio/debug/apk-analyzer) | Inspect a Multiboot image before running it. Show its entry point, load ranges, size, and SHA-256, with a comparison against another image. |
| Device Manager configures and controls virtual devices. [Device Manager](https://developer.android.com/studio/run/managing-avds) | Control one IDE-owned QEMU session, show its actual state, pause or resume it, and save a screenshot. Use a disposable ArcticFS copy when a disk is needed. [QEMU QMP](https://www.qemu.org/docs/master/interop/qemu-qmp-ref.html) |
| System traces correlate lifecycle and resource events. [System trace](https://developer.android.com/studio/profile/cpu-profiler) | Measure compilation and QEMU startup on the host. Include exact guest serial milestones such as boot screen and graphics readiness. |
| Native debugging can stop at source breakpoints and inspect state. [Native debugging](https://developer.android.com/studio/debug) | Preserve kernel symbols from the exact boot build. Attach GDB over a private QEMU debugger transport and inspect registers and guest memory while paused. [QEMU GDB](https://www.qemu.org/docs/master/system/gdb.html) |
| Device Explorer opens files from the target. [Device Explorer](https://developer.android.com/studio/debug/device-file-explorer) | Browse and export files from a validated, read-only copy of an ArcticFS image. |
| Managed devices run repeatable guest tests. [Managed-device tests](https://developer.android.com/studio/test/managed-devices) | Run boot, input, and persistence smoke tests sequentially. Keep the image hash, serial output, and screenshot with the result. |

The standard ELF export is a minimal loader image. The IDE's kernel
debug profile separately builds an ELF32 symbol file from the exact boot
build. Emulator tests use one QEMU instance with 32 MB of RAM and one TCG
vCPU, without a guest network adapter or physical disks.

### Build and test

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
local .NET tool package can be created and launched. The Windows job builds
the desktop IDE and exercises its interpreter and test workers.

Run the same worker checks locally after building the IDE. Add `-Desktop`
in an interactive Windows session to exercise the editor windows as well.

~~~powershell
dotnet build ArcticC.Ide/ArcticC.Ide.csproj -c Release
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\scripts\Test-IdeWorkflow.ps1 -IdePath .\ArcticC.Ide\bin\Release\net10.0-windows\ArcticC.Ide.exe
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\scripts\Test-IdeWorkflow.ps1 -IdePath .\ArcticC.Ide\bin\Release\net10.0-windows\ArcticC.Ide.exe -Desktop
~~~

The tests use temporary projects and a separate recovery directory. They cover
draft recovery, save conflicts, project switching, run and build targets,
search, definition jumps, workspace checks, test execution, and the Designer
with the localhost preview. Pass `-NativeToolchainDirectory` to the desktop
runner to exercise the debugger with a local GCC and GDB toolchain.

Run the QEMU controls smoke test in an interactive Windows session with GCC and
a local QEMU executable. Its default scenario boots without disks. Add
`-TemporaryStorage` to repeat with a fresh 1 MiB virtual disk, or
`-MissingGuestReady` to verify the deadline with a guest waiting for serial
input.

~~~powershell
& .\scripts\Test-IdeQemuControls.ps1 -IdePath .\ArcticC.Ide\bin\Release\net10.0-windows\ArcticC.Ide.exe -QemuPath 'C:\Tools\QEMU\qemu-system-i386.exe'
~~~

The reference OS browser preview has a separate, opt-in Windows smoke test.
Run it on a desktop session with GCC and a trusted QEMU executable. It copies
the example into a temporary project and opens one emulated guest with 32 MB
of RAM, one CPU, and a temporary ArcticFS image. The test fetches the actual
framebuffer from localhost and checks that stopping the preview closes both
the guest and server.

~~~powershell
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\scripts\Test-IdeDesignerPreview.ps1 -IdePath .\ArcticC.Ide\bin\Release\net10.0-windows\ArcticC.Ide.exe -QemuPath 'C:\Tools\QEMU\qemu-system-i386.exe' -TimeoutSeconds 60
~~~

## License

The interpreter, compiler, IDE and freestanding system/kernel are available
under the [GNU GPL version 2 only](LICENSE). Application runtime, standard
library and SDK components retain MIT terms. See [LICENSING.md](LICENSING.md)
for the complete component scope, output permissions and third-party notices.
