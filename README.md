# ArcticC

[![CI](https://github.com/zannx/ArcticC/actions/workflows/ci.yml/badge.svg)](https://github.com/zannx/ArcticC/actions/workflows/ci.yml)
[![CodeQL](https://github.com/zannx/ArcticC/actions/workflows/codeql-analysis.yml/badge.svg)](https://github.com/zannx/ArcticC/actions/workflows/codeql-analysis.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

ArcticC is a small, experimental programming language interpreter written in
C#. Source files use the `.arcticc` extension and pass through a lexer, parser,
and evaluator.

The project is in alpha. Its deliberately small language currently includes:

- decimal, Boolean, string, and character values;
- Unicode identifiers and assignment-based variables;
- arithmetic expressions with conventional precedence;
- `if`/`else` statements with strict Boolean conditions;
- functions with parameters, calls, and optional return values;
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

## Command line

During development, prefix each command with `dotnet run --project ArcticC --`:

| Command | Purpose |
| --- | --- |
| `run <source>` | Run a file, or read standard input when `<source>` is `-`. |
| `run --trace <source>` | Show the lexer/parser trace and run the source. |
| `tokens <source>` | Print the token stream without running the program. |
| `ast <source>` | Print the parsed representation without running the program. |
| `repl` | Start the interactive read-evaluate-print loop. |
| `--help`, `-h` | Show command usage. |
| `--version`, `-V` | Show the ArcticC version. |

Running ArcticC without arguments also starts the REPL for compatibility with
the original interface. For `run`, `--trace` may appear before or after the
source argument.

Normal program output is written to standard output. Trace output and
diagnostics are written to standard error. A command exits with `0` on success,
`1` for an ArcticC language diagnostic, and `2` for invalid command usage or a
source-file read error.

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
- `docs/` — language documentation.

CI runs the build and test suite on Windows and Linux. It also verifies that the
local .NET tool package can be created and launched.

## Current limits

ArcticC intentionally exposes only the syntax documented in the language
reference. In particular, it does not currently implement loops, `switch`,
`break`, `continue`, imports, or comparison operators other than `==`.

## License

ArcticC is available under the [MIT License](LICENSE).
