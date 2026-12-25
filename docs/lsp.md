# ArcticC language server

Run `arcticc lsp` from an editor that supports the
[Language Server Protocol](https://microsoft.github.io/language-server-protocol/specifications/lsp/3.17/specification/).
The server communicates over standard input and output and writes its own
errors to standard error. It checks source code without running the program.

## VS Code

The [extension](../editors/vscode) needs a separate ArcticC command-line
installation that includes `lsp`. Check that `arcticc --help` lists the command.
With the local package available, run this from the repository root.

~~~sh
code --install-extension artifacts/ArcticC-1.0.0/arcticc-language-1.0.0.vsix
~~~

You can also use **Extensions → Install from VSIX…**. Open a trusted workspace
and an `.arcticc` file. For a CLI outside PATH, set **ArcticC: Executable**
in user settings to the full executable path and reload the window. For
example, after `dotnet build ArcticC/ArcticC.csproj -c Release`, select
`ArcticC/bin/Release/net10.0/ArcticC.exe` on Windows or
`ArcticC/bin/Release/net10.0/ArcticC` on Linux.

Try the following example. Hover over the call to see its signature, use
**Go to Definition** on `seštej`, then replace `2` at the call site with
`"dva"` to see the type diagnostic. Type `math.` to list module exports.

~~~arcticc
import "std:math" as math;
func seštej(a: number, b: number = 1): number {
    return a + b;
}
print(math.clamp(seštej(3, 2), 0, 10));
~~~

## Other editors

Use the executable `arcticc`, arguments `["lsp"]`, language ID `arcticc`,
and file pattern `*.arcticc`. With a local .NET build, `dotnet` plus arguments
`["/absolute/path/to/ArcticC.dll", "lsp"]` also works. No port is needed.

| Editor action | Server behavior |
| --- | --- |
| Open, change or save | Publish the first strict checker diagnostic, or an empty list. Use unsaved source buffers for imports and recheck affected open documents. |
| Close | Clear diagnostics and revert imports to the file on disk. |
| Complete | Offer visible locals, functions, types and exported members of aliased modules. Replace the whole token under the caret. |
| Hover and signature help | Show signatures including annotations and literal defaults. Highlight the current argument for positional and named calls. |
| Go to Definition | Navigate to function and type declarations and local import files. Embedded libraries have no local file location. |
| Format Document | Return the ArcticC formatter's whole-file edit. Invalid or already formatted source produces no edits. |

The server accepts incremental and whole-document changes. Positions are
zero-based UTF-16 offsets. Each JSON-RPC 2.0 body is UTF-8 encoded and
prefixed with the byte count in `Content-Length`. Incoming frames are limited
to 8 KiB of headers and 16 MiB of JSON. A normal session ends with the
`shutdown` request and `exit` notification.

## Build and test the extension

Use Node.js 20.20 or newer with npm. From the repository root, run

~~~sh
npm --prefix editors/vscode run package
~~~

The packaging script stages the client in a temporary directory, installs
the locked runtime dependencies with `npm ci`, includes the project license
and generates `THIRD-PARTY-NOTICES.txt` from every dependency's license.
It uses `@vscode/vsce@3.6.2` to create
`artifacts/ArcticC-1.0.0/arcticc-language-1.0.0.vsix`. The client JavaScript
and dependencies are included as source files. The script does not install
or publish the extension.

For protocol tests including a real subprocess, run

~~~sh
dotnet test ArcticC.Tests --filter "FullyQualifiedName~LanguageServerLspTests|FullyQualifiedName~ModuleCompletionTests"
~~~

For a VS Code extension development session, put the new CLI on PATH
and run the following in PowerShell from the repository root.

~~~powershell
npm --prefix editors/vscode ci --ignore-scripts
$extension = (Resolve-Path editors/vscode).Path
code --extensionDevelopmentPath="$extension" --extensionTestsPath="$extension/test/integration.js"
~~~

The editor test checks completion, Go to Definition, signature help and
formatting on an unsaved Unicode document.
