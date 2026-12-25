# ArcticC for VS Code

Install the extension and open a trusted VS Code window. ArcticC automatically
installs the latest stable CLI privately for VS Code. Open an `.arcticc` file
for diagnostics and completion. English keywords work in every file. Start a
file with `#jezik sl` to enable Slovenian keywords too.

~~~arcticc
#jezik sl
func seštej(a: število, b: število): število {
    vrni a + b;
}
izpiši($"Vsota je {seštej(3, 4)}.");
~~~

`izpiši` works with CLI 1.0.1 and later. The older `izpisi` and English
`print` also work.

## Run a program

Save the example as `hello.arcticc` and click **▶ Run File** at the top
right of the editor. You can also choose **ArcticC: Run File** from the
Command Palette. The integrated terminal shows `Vsota je 7.` and accepts
keyboard input for interactive programs.

Run File saves changes to the selected file before starting. Canceling a
save cancels the run. Open a folder in VS Code to run with the program's
directory as the working directory. When no folder is open, VS Code uses
your home directory. The button is available in trusted windows.

To run the same example manually, open a **new integrated terminal** in
the program's directory.

~~~sh
arcticc --version
arcticc run hello.arcticc
~~~

## Debug a program

Open `hello.arcticc` in a trusted window. Click the gutter beside the
`izpiši` call or press **F9** on that line. Press **F5** or click
**ArcticC: Debug File** beside Run File. The debugger saves the file and
stops **before** the call. Press **F11** to enter `seštej`. Expand
**Variables → Locals** to see `a = 3` and `b = 4`.

| Key | Action |
| --- | --- |
| F9 | Add or remove a line breakpoint, including in an imported source file |
| F5 | Start debugging or continue to the next breakpoint |
| F10 | Step over a call |
| F11 | Step into a function |
| Shift+F11 | Step out to the caller |
| Shift+F5 | Stop debugging |

With no executable breakpoints, the debugger pauses on the first statement.
Select a frame in **Call Stack** to inspect its variables. Hover over a name
or add it to **Watch**. Expand objects and collections in **Variables**.
The **Debug Console** shows program output and errors. When `readLine()`
requests input, type a line there and press Enter.

Debugging works without `launch.json`. To pass arguments, add an entry like
this to the `configurations` array in `.vscode/launch.json`.

~~~json
{
  "type": "arcticc",
  "request": "launch",
  "name": "Debug ArcticC",
  "program": "${file}",
  "cwd": "${fileDirname}",
  "args": ["one", "two"],
  "stopOnEntry": true
}
~~~

The working directory defaults to the program's directory. Set `stopOnEntry`
to `false` to run until a breakpoint or exit. Debug File uses the bundled
ArcticC interpreter on .NET 10, independent of the CLI selected for Run File.
It steps through the main interpreter thread and local imports. Worker threads
and embedded `std:` functions run without stopping. Breakpoints are unconditional.
Watches accept variable names. Previews show up to 256 children and 1,024
characters of a string.

## CLI installation and updates

The extension checks [ArcticC releases on GitHub](https://github.com/zannx/ArcticC/releases)
at startup in a trusted window, reusing a successful check for 24 hours.
To check immediately, run **ArcticC: Install or Update CLI** from the Command
Palette. It verifies the package size and SHA-256 digest from GitHub and checks
the CLI version before switching. A failed update keeps the working copy.

ArcticC uses the .NET 10 runtime. When it cannot find that runtime on PATH,
it requests a local runtime from Microsoft's
[.NET Install Tool](https://marketplace.visualstudio.com/items?itemName=ms-dotnettools.vscode-dotnet-runtime).
The CLI lives in VS Code extension storage. Only new integrated terminals get
its PATH entry. Existing terminals and system installations are unchanged.
Native compilation still needs a compatible GCC toolchain.

- Set `arcticc.executable` to your own executable to skip managed installation.
- Set `arcticc.cli.autoInstall` to `false` to use `arcticc` on PATH instead.
- Set `arcticc.languageServer.enabled` to `false` to turn off background
  diagnostics and completion. Clicking **Run File** can still install and run
  the CLI according to your CLI settings.

Reload the window after changing these settings. In Restricted Mode the
extension provides highlighting without downloading or running the CLI.
For a first offline setup, provide an existing executable. Use the **ArcticC CLI**
output channel for installation details.

## Code assistance

The language server starts when you open ArcticC code. It provides
diagnostics, completion for locals and module exports, hover, signature
help, Go to Definition and Format Document.

Try typing `math.` after the import to explore the module.

~~~arcticc
import "std:math" as math;
print(math.clamp(12, 0, 10));
~~~

See the [server and build instructions](https://github.com/zannx/ArcticC/blob/master/docs/lsp.md)
for other editors and local development. Report issues in the
[ArcticC issue tracker](https://github.com/zannx/ArcticC/issues).

## Licenses

Copyright (c) 2020 Žan Luka Artič and respective copyright holders.
The extension uses GPL-2.0-only. The standalone TextMate grammar uses MIT.
The VSIX includes both licenses and notices for all runtime dependencies.
The bundled debug adapter's source and build project are in `debug/source.zip`.
