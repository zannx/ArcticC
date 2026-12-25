# ArcticC for VS Code

Open an `.arcticc` file to start the ArcticC language server. The extension
supports diagnostics, local and module completion, hover, signature help,
Go to Definition for functions and types, and Format Document.

Install the ArcticC CLI with `arcticc lsp` support separately. If the CLI is
outside your PATH, set **ArcticC: Executable** to the full executable path
in VS Code user settings, then reload the window. Open a trusted local
workspace. The extension launches the server over standard input and output.

Try typing `math.` after the import to explore the module.

~~~arcticc
import "std:math" as math;
print(math.clamp(12, 0, 10));
~~~

See the [server and build instructions](https://github.com/zannx/ArcticC/blob/master/docs/lsp.md)
for other editors and local development.

Copyright (c) 2020 Žan Luka Artič and respective copyright holders.
ArcticC is licensed under GPL-2.0-only. The installable extension includes
the full GPL license and the notices for its dependencies.
