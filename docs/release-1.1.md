# ArcticC 1.1.0

[Download the release](https://github.com/zannx/ArcticC/releases/tag/v1.1.0)
or start with the [browser course in English](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=signal&lang=en)
or [Slovenian](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=signal&lang=sl).
The browser runs ArcticC locally and saves completed exercises on your device.

## Install the CLI

Download `ArcticC.1.1.0.nupkg` into an empty folder. Verify the download
against `SHA256SUMS`. With the .NET 10 SDK, open that folder and run the
following commands to install a private copy.

~~~sh
dotnet tool install ArcticC --tool-path .tools --version 1.1.0 --source .
.tools/arcticc --version
~~~

Expect `ArcticC 1.1.0`. Use `.tools/arcticc` in place of `arcticc` below,
or add the full path of the tools directory to your PATH. For an existing
global .NET tool, use `dotnet tool update --global ArcticC --version 1.1.0 --source .`.

## Windows x64

Extract `ArcticC-1.1.0-win-x64.zip` into a fresh directory. Install the
.NET 10 Desktop Runtime for x64. Open `ArcticC.Ide.exe` to choose a project
or run `.\ArcticC.exe --version` in PowerShell. Use GCC for native compilation.

## Try a project

~~~sh
arcticc new --list
arcticc new game IceRun
arcticc test IceRun/tests
arcticc run IceRun/main.arcticc
~~~

The [other templates](templates.md) include a temperature converter with a
visual layout in the local browser host and an LED simulator that generates
an Arduino sketch. Compiling and uploading the sketch require a board toolchain.

## Install libraries offline

~~~sh
arcticc install telemetry --bundled --project readings
arcticc install --locked --bundled --project readings
arcticc pkg list --project readings
~~~

The CLI pins `telemetry` and its dependency `series`. Existing `pkg` commands
continue to work. See the [package guide](packages.md) for registry selection
and the [compatibility policy](compatibility.md) for upgrading.

## Debug and share

Use [VS Code extension 1.4.0](lsp.md) to set breakpoints and step through
programs. Editors can also start the debug adapter with `arcticc dap`.
The [project directory](https://arcticc-playground.clean-gecko-7746.chatgpt.site/projects.html) includes a standalone
example with tests and GitHub Actions. Its workflow keeps the tested 1.0.1
tool pinned for reproducible builds. ArcticC OS has its own release schedule.
