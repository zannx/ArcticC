# ArcticC for VS Code

Open an `.arcticc` file for syntax highlighting. English keywords work in
every file. Start a file with `#jezik sl` to enable Slovenian keywords too.

~~~arcticc
#jezik sl
func seštej(a: število, b: število): število {
    vrni a + b;
}
izpiši($"Vsota je {seštej(3, 4)}.");
~~~

`izpiši` is the preferred Slovenian spelling in both keyword modes.
The extension also highlights `izpisi` and `print`. **CLI 1.0.0 users**
can use either of those spellings in the example. To run `izpiši` and
get accurate diagnostics, use a CLI with the updated language server
and compiler.

## Code assistance

Install the [ArcticC CLI](https://github.com/zannx/ArcticC/releases)
with `arcticc lsp` support to get diagnostics, completion for locals and
module exports, hover, signature help, Go to Definition and Format Document.
The extension launches the server over standard input and output in
trusted workspaces.

If the CLI is outside PATH, set **ArcticC: Executable** to its full path
in VS Code user settings. For syntax highlighting alone, turn off
**ArcticC › Language Server: Enabled**. Reload the window after changing
either setting. In Restricted Mode, highlighting remains available and
the extension leaves the server off.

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
