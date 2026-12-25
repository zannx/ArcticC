# ArcticC 1.0.0

This release defines the [1.x compatibility policy](compatibility.md) for the
language, its CLI, imports, libraries and supported project formats. Version
1.0.0 belongs to the language toolchain. ArcticC OS has its own version and
release schedule.

## Quick start on Windows

Extract the Windows zip into a new directory. It contains the CLI, IDE,
examples, documentation, license notices and source. Install the .NET 10
Desktop Runtime for x64. Open `ArcticC.Ide.exe` to use the IDE or run these
commands in PowerShell from the extracted directory.

```powershell
.\ArcticC.exe --version
.\ArcticC.exe check --strict Examples/typed.arcticc
.\ArcticC.exe run Examples/typed.arcticc
.\ArcticC.exe run Examples/workers.arcticc
```

The version is `ArcticC 1.0.0`. The two programs print `22 C` and
`338350,2686700`. For VS Code, install the VSIX and point the user setting
`arcticc.executable` to the extracted `ArcticC.exe`. The extension uses the
same language server available to other editors through `arcticc lsp`.

## Install the .NET tool

With the .NET 10 SDK and the local package directory, choose a new tool
directory. Adjust the package path if you are outside the checkout.

```sh
dotnet tool install --tool-path .tools ArcticC --version 1.0.0 --source ./artifacts/ArcticC-1.0.0
.tools/arcticc --version
```

On Windows use `.tools\arcticc.exe`. The interpreter and editor services
work without GCC. The native compiler requires a compatible GCC toolchain.

## Changes and boundaries

- [Faster native loops](optimizations.md) specialize short integer functions
  and indexed or sequential reads from arrays and lists. Debug builds
  preserve statement-level stepping.
- [Optional annotations](types.md) check fields, locals, parameters and
  return values. Unknown values retain dynamic behavior.
- [Library packages](packages.md) use source archives, exact dependency
  versions and SHA-256 lock files. Publish to a directory, optionally shared.
  An HTTPS endpoint can serve a registry for downloads. Use an existing
  trusted source for the initial lock file.
- [ARM64 and RV64](linux-targets.md) produce Linux executables. The
  freestanding kernel continues to target x86. QEMU user-mode execution
  verifies the sample programs. Physical boards require separate testing.
- [Language server](lsp.md) provides diagnostics, completion, signatures,
  definitions, hover and formatting over standard I/O.
- [Worker threads](concurrency.md) support asynchronous hosted jobs, with
  private state, one scalar input and one scalar result per job. Up to 32
  jobs can be outstanding.

## Verification from source

Use a clean checkout, the .NET 10 SDK and a trusted compiler. The test
suite detects `ARCTICC_TEST_GCC`, `ARCTICC_TEST_GDB` and
`ARCTICC_TEST_QEMU` as absolute executable paths. Check the skipped count
when a tool is absent.

```sh
dotnet build ArcticC.sln -c Release
dotnet test ArcticC.sln -c Release --no-build
dotnet pack ArcticC -c Release --no-build -o artifacts/ArcticC-1.0.0
```

Run `bash scripts/test-linux-targets.sh` on Linux with the two
[cross toolchains and QEMU](linux-targets.md). See the [package demo](packages.md)
for transitive locked installation and [editor instructions](lsp.md) for VSIX
packaging and VS Code integration tests. On Windows, build and test the IDE.

```powershell
dotnet build ArcticC.Ide -c Release
powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -File .\scripts\Test-IdeWorkflow.ps1 -IdePath .\ArcticC.Ide\bin\Release\net10.0-windows\ArcticC.Ide.exe
```
