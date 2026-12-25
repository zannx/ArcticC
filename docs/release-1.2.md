# ArcticC 1.2.0

[Download ArcticC 1.2.0](https://github.com/zannx/ArcticC/releases/tag/v1.2.0)
or start with [ArcticC Academy](https://arcticc-playground.clean-gecko-7746.chatgpt.site/academy.html).
The interpreter, compiler and Windows IDE now include four new standard modules.
Existing 1.1 projects keep their package and command formats.

## What's new

- Build a maze with `std:game`, plot readings with `std:ui`, serve a local
  report with `std:web` and simulate a debounced button or generate an
  Arduino Uno sketch with `std:board`. See the [SDK guide](sdk.md).
  The browser supports the three offline modules. Run the server with the CLI.
  Compiling and uploading a sketch requires a board toolchain.
- Work through [32 exercises](course.md) in English or Slovenian. Three
  [project challenges](challenges.md) include downloadable starters, a test
  runner and an optional GitHub workflow. Existing lesson progress is preserved.
- Search the [registry](registry.md) and try `sensor-units@1.0.0`.
  Contributors can submit versioned MIT libraries for review. The CLI
  still includes `series` and `telemetry` for offline installs.
- [Teaching materials](education.md) include printable worksheets, instructor
  solutions and two lesson plans. [Project statistics](ecosystem.md) report
  reviewed public repositories and linked authors with a dated methodology.

## Windows x64

Verify the downloaded ZIP against `SHA256SUMS`. Extract
`ArcticC-1.2.0-win-x64.zip` into a fresh folder and install the .NET 10
Desktop Runtime for x64. Open `ArcticC.Ide.exe` or run these PowerShell
commands from the folder containing the executables.

~~~powershell
.\ArcticC.exe --version
.\ArcticC.exe run Examples/sdk/game/main.arcticc
~~~

## CLI installation and updates

With the .NET 10 SDK, download `ArcticC.1.2.0.nupkg` into an empty folder.
Verify its SHA-256 digest and run the following there.

~~~sh
dotnet tool install --global ArcticC --version 1.2.0 --source .
arcticc --version
~~~

For an existing global tool, use
`dotnet tool update --global ArcticC --version 1.2.0 --source .`.
Expect `ArcticC 1.2.0`. The [VS Code extension](lsp.md) remains at 1.4.0.
Its **ArcticC: Install or Update CLI** command manages a separate installation.

## Verify the SDK

From the source archive or Windows folder with Python 3.10+ and the global CLI installed, run

~~~sh
python -B Examples/sdk/verify.py --arcticc arcticc
~~~

This runs the module tests, maze, dashboard, HTTP and simulated board examples.
The web example serves a single request on loopback. Check the [compatibility
guide](compatibility.md) before targeting a native or freestanding platform.
