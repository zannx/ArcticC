# ArcticC language server

Run `arcticc lsp` from an editor that supports the
[Language Server Protocol](https://microsoft.github.io/language-server-protocol/specifications/lsp/3.17/specification/).
The server communicates over standard input and output and writes its own
errors to standard error. It checks source code without running the program.

## VS Code

The [VS Code extension](../editors/vscode) includes the
[standalone TextMate grammar](../editors/grammar) version 1.0.1. It recognizes English
and Slovenian syntax in `.arcticc` files. Highlighting works in Restricted
Mode and without a compiler. To turn off the background language server, set
`arcticc.languageServer.enabled` to `false` in user settings.

Install [ArcticC from the Marketplace](https://marketplace.visualstudio.com/items?itemName=arcticc.arcticc-language)
with the VS Code command or choose **Extensions → Install from VSIX…** for
a local build. The VSIX in the ArcticC 1.0.1 release is extension 1.1.1 and
requires a separate CLI installation.

~~~sh
code --install-extension arcticc.arcticc-language
~~~

Starting with version 1.3.0, click **▶ Run File** in the editor title or use
**ArcticC: Run File** from the Command Palette in a trusted window. The
extension saves the selected file and runs it with the configured CLI. The
integrated terminal accepts input and shows output and errors. An explicit
run can use the CLI even when the language server is off.

### Debugging in VS Code

Extension 1.4.0 includes a [debug adapter](https://microsoft.github.io/debug-adapter-protocol/overview)
and a matching interpreter. Use **F9** on an executable statement and **F5**
in a trusted window. With no breakpoint, the default launch stops before
the first executable statement. Use **F10**, **F11** and **Shift+F11** to
step over, into and out of calls. See the [extension guide](../editors/vscode/README.md#debug-a-program)
for variables, input, limitations and optional launch settings.

The adapter runs in a separate process. The VSIX includes its sources
in `debug/source.zip`. After extraction, build them with
`dotnet build editors/vscode/adapter/ArcticC.csproj -c Release`. Development
builds of the CLI also expose `arcticc dap` on standard input and output.
The published CLI 1.0.1 is still sufficient for Run File and the language server.

### CLI installation

Since version 1.2.0, the extension installs the latest stable CLI by default
when activated in a trusted window.
It checks GitHub again on activation after 24 hours. Run **ArcticC: Install or
Update CLI** to check immediately. Open a new integrated terminal and check
`arcticc --version`. The extension uses .NET 10 on PATH or requests it through
Microsoft's .NET Install Tool. System PATH and global tools stay unchanged.

To opt out, set `arcticc.cli.autoInstall` to `false` for the CLI on PATH or
set **ArcticC: Executable** to a specific executable. Reload the window. For
example, after `dotnet build ArcticC/ArcticC.csproj -c Release`, select
`ArcticC/bin/Release/net10.0/ArcticC.exe` on Windows or
`ArcticC/bin/Release/net10.0/ArcticC` on Linux.

Both keyword modes highlight the preferred Slovenian `izpiši`, the
legacy `izpisi` and `print`. The CLI supplies the compiler and language
server. CLI 1.0.1 adds support for `izpiši` in programs and editor checks.
With CLI 1.0.0, replace `izpiši` in the example with `izpisi` or `print`.

Try the following example. Hover over the call to see its signature, use
**Go to Definition** on `seštej`, then replace `2` at the call site with
`"dva"` to see the type diagnostic. Type `math.` to list module exports.

~~~arcticc
import "std:math" as math;
func seštej(a: number, b: number = 1): number {
    return a + b;
}
izpiši(math.clamp(seštej(3, 2), 0, 10));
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

Use the .NET 10 SDK and Node.js 20.20 or newer with npm. Run the TextMate and Oniguruma tests
before packaging. Start at the repository root.

~~~sh
cd editors/grammar
npm ci --ignore-scripts
npm test
cd ../vscode
npm ci --ignore-scripts
npm test
npm run package
cd ../..
~~~

The packaging script stages the client in a temporary directory, copies
the grammar and its MIT license directly from `editors/grammar`, installs
the locked runtime dependencies with `npm ci`, includes the GPL project
license and generates `THIRD-PARTY-NOTICES.txt` from every dependency's license.
It uses `@vscode/vsce@3.6.2` to create
`artifacts/ArcticC-<version>/arcticc-language-<version>.vsix` with the
version from `editors/vscode/package.json`. The client JavaScript
and dependencies are included as source files. The script does not install
or publish the extension.

For protocol tests including a real subprocess, run

~~~sh
dotnet test ArcticC.Tests --filter "FullyQualifiedName~LanguageServerLspTests|FullyQualifiedName~ModuleCompletionTests|FullyQualifiedName~DebugAdapterTests|FullyQualifiedName~InterpreterDebuggerTests"
~~~

For a VS Code extension development session, run the following in PowerShell
from the repository root. Set `arcticc.executable` to test a specific build.

~~~powershell
Push-Location editors/vscode
npm ci --ignore-scripts
npm run sync-grammar
npm run build-debug
$extension = (Get-Location).Path
Pop-Location
code --install-extension ms-dotnettools.vscode-dotnet-runtime
code --extensionDevelopmentPath="$extension" --extensionTestsPath="$extension/test/integration.js"
~~~

The editor test checks that the installed grammar and license match the
standalone files byte for byte. It checks completion, Go to Definition,
signature help and formatting on an unsaved Unicode document. It also
checks that Run File saves edits and runs the program successfully. It
starts a debug session with a line breakpoint, steps into a function,
reads a variable, steps out and checks the final output. Rerun
`npm run build-debug` after modifying the interpreter or adapter and
`npm run sync-grammar` in `editors/vscode` after changing the standalone
grammar during extension development. Packaging always copies the source.

## Marketplace release checklist

1. In [Manage Publishers & Extensions](https://marketplace.visualstudio.com/manage),
   check that your account can publish under the `arcticc` publisher ID.
   The manifest declares `arcticc.arcticc-language`. If your actual publisher
   differs, update `publisher` in `editors/vscode/package.json` and the
   extension ID in the editor test before building. Check the listing for
   the latest published extension version and use a new version.
2. Review [Microsoft's publishing guide](https://code.visualstudio.com/api/working-with-extensions/publishing-extension).
   For a manual release, sign in to the management page. For command-line
   publishing, use a Microsoft Entra identity authorized for that publisher.
   Check its permissions from `editors/vscode` with the following command.
   Keep credentials out of command arguments, configuration files and logs.

   ~~~sh
   npm exec --yes --package=@vscode/vsce@3.6.2 -- vsce verify-pat arcticc --azure-credential
   ~~~

3. Run the tests and packaging commands above. Install the exact VSIX
   locally, check the changelog and licenses, and open an ArcticC file in
   both keyword modes. Retain the matching source and license notices.
4. Once authorized to publish, upload the tested VSIX in the publisher
   portal. Alternatively, publish that same file from `editors/vscode`
   with the verified identity. Run these commands in `editors/vscode`
   to make the release public.

   ~~~sh
   version=$(node -p "require('./package.json').version")
   npm exec --yes --package=@vscode/vsce@3.6.2 -- vsce publish --azure-credential --packagePath "../../artifacts/ArcticC-$version/arcticc-language-$version.vsix"
   ~~~

5. For a separate GitHub release of the extension, use the tag
   `vscode-v<version>` on the merged commit and attach the tested VSIX.
   Leave **Set as the latest release** unchecked. Check that the repository's
   latest release still provides the CLI package used by automatic installation.
